# Battery-Life Estimate Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Learn, per native device, how many hours of use a 5% drop takes, keep it in a file, and show hours left in the tooltip.

**Architecture:** Pure logic in LGSTrayCore (`DrainEstimator` over a serializable `DeviceDrainHistory`), a small JSON store (`BatteryHistoryStore`), a tooltip suffix in `DeviceDisplay`, and thin wiring in `LogiDeviceCollection.OnUpdateMessage`, which already runs every reading on the dispatcher thread.

**Tech Stack:** .NET 10, System.Text.Json, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-15-battery-life-estimate-design.md`

## Global Constraints

- Drop size 5 (percentage points); keep the last 10 samples; estimate = level ÷ 5 × mean of samples.
- A gap between consecutive readings counts only when `0 < gap ≤ pollPeriod + retryTime × 3` seconds (`NativeDeviceManagerSettings`, 600 and 10 by default → 630 s).
- Native devices only (`LogiDevice.IsNative`); G Hub devices get no estimate.
- File: `%LOCALAPPDATA%\LGSTray\battery-history.json`, keyed by `DeviceId`. Missing or unreadable → empty history, never an exception.
- Tooltip, on battery only, not stale, level known: `G703 LIGHTSPEED, 60% · ~36 h left`; under one hour `· <1 h left`.
- Test: `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run --kind test -- dotnet test LGSTrayTests`; build: `... --kind project -- dotnet build LGSTrayBattery.sln -c Release` → 0 warnings.

## Review Focus

- **Restart mid-drop:** the saved anchor and last-reading time survive; the downtime is one long gap and is not counted.
- **A big jump at once** (e.g. 60 → 52 after a counted gap): one sample, normalised to hours per 5 points.
- **Zero use time at a drop** (first reading after a long gap already 5 below the anchor): no sample, anchor moves. A 0 h sample would make the estimate "<1 h left" for ten drops.
- **Concurrent tray instances or a crash mid-write:** the file is written to a temp file and moved over, so a half-written file never replaces a good one.
- **Device ids that aren't stable:** devices without a serial or unit id fall back to `DeviceName.GetHashCode()` in the helper, which .NET randomises per process, so their history resets on each helper restart. The G703 reports a unit/model id; this is a known limit, not fixed here.

---

### Task 1: DrainEstimator

**Files:**
- Create: `LGSTrayCore/DrainEstimator.cs`
- Test: `LGSTrayTests/DrainEstimatorTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record DrainSample(double Hours, DateTimeOffset RecordedAt);`
  - `public sealed class DeviceDrainHistory { List<DrainSample> Samples; double? AnchorLevel; double AnchorUseHours; DateTimeOffset? LastReading; }` (public get/set, JSON-friendly)
  - `public static class DrainEstimator { const double DropSize = 5; const int MaxSamples = 10; static bool Observe(DeviceDrainHistory h, double level, PowerSupplyStatus status, DateTimeOffset time, TimeSpan maxGap); static TimeSpan? TimeLeft(DeviceDrainHistory h, double level); }` — `Observe` returns true when `h` changed.

Rules for `Observe` (spec "Behaviour"):
- `level < 0` or status not one of DISCHARGING / CHARGING / FULL → no change.
- CHARGING or FULL → clear anchor, use time and last reading (samples kept).
- DISCHARGING, no anchor → anchor = level, use = 0, last = time.
- DISCHARGING with anchor → add `time − last` to use when `0 < gap ≤ maxGap`; last = time; then
  - level > anchor → anchor = level, use = 0;
  - level ≤ anchor − 5 → if use > 0 record `use × 5 / (anchor − level)` (trim to last 10); anchor = level, use = 0;
  - otherwise nothing more.

- [ ] **Step 1: Write the failing tests** (`maxGap` = 630 s, readings 10 min apart unless stated):
  - `FirstDischargingReading_SetsAnchor` — anchor 60, use 0, no samples.
  - `ShortGaps_Accumulate` — 60 at t0, 59 at +10 min, 58 at +20 min → use = 20 min, no sample.
  - `LongGap_IsNotCounted` — 60 at t0, 60 at +8 h → use 0.
  - `FivePointDrop_RecordsSample` — 60, then 55 after 30 counted gaps of 10 min → one sample of 5.0 h; anchor 55, use 0.
  - `BigDrop_IsNormalisedToFivePoints` — 60 → 50 after 4 h counted → sample 2.0 h.
  - `DropWithNoUseTime_RecordsNothing` — 60, then 54 after a 9 h gap → no sample, anchor 54.
  - `WobbleUp_WithinAnchor_ChangesNothing` — anchor 60, reading 58 then 59 → anchor stays 60, use keeps growing.
  - `ReadingAboveAnchor_RestartsDrop` — anchor 60, reading 61 → anchor 61, use 0.
  - `Charging_DiscardsPartialDrop_KeepsSamples` — one sample, anchor set → CHARGING → anchor null, use 0, last null, 1 sample.
  - `UnknownLevel_Ignored` — level −1 → returns false, nothing changed.
  - `KeepsLastTenSamples` — 12 drops → 10 samples, oldest two gone.
  - `TimeLeft_NoSamples_IsNull`; `TimeLeft_IsLevelOverFiveTimesMean` — samples 2 h and 4 h, level 60 → 36 h.
- [ ] **Step 2:** Run the tests. Expected: FAIL (types missing).
- [ ] **Step 3:** Implement `LGSTrayCore/DrainEstimator.cs` per the rules above.
- [ ] **Step 4:** Run the tests. Expected: PASS; full suite green.
- [ ] **Step 5:** Commit.

### Task 2: BatteryHistoryStore

**Files:**
- Create: `LGSTrayCore/BatteryHistoryStore.cs`
- Test: `LGSTrayTests/BatteryHistoryStoreTests.cs`

**Interfaces:**
- Consumes: `DeviceDrainHistory` (Task 1).
- Produces: `public sealed class BatteryHistoryStore(string path) { static string DefaultPath; DeviceDrainHistory Get(string deviceId); void Save(); }` — loads lazily on first `Get`; `Get` creates and keeps an empty history for an unknown id; `Save` writes all histories as JSON to `path + ".tmp"` then `File.Move(..., overwrite: true)`, creating the directory. A failed write is swallowed (the estimate is a convenience).

- [ ] **Step 1: Write the failing tests** (temp directory per test):
  - `MissingFile_GivesEmptyHistory`.
  - `CorruptFile_GivesEmptyHistory` (file content `{not json`).
  - `SaveThenLoad_RoundTrips` — a history with 2 samples, anchor 55, use 1.5 h, last reading → a new store on the same path returns equal values.
  - `Save_CreatesDirectory` — path under a directory that doesn't exist.
  - `Histories_AreKeptPerDevice` — two ids round-trip independently.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run. Expected: PASS; suite green.
- [ ] **Step 5:** Commit.

### Task 3: Tooltip and wiring

**Files:**
- Modify: `LGSTrayCore/DeviceDisplay.cs`, `LGSTrayCore/LogiDevice.cs`, `LGSTrayUI/LogiDeviceCollection.cs`, `LGSTrayUI/App.xaml.cs`
- Test: `LGSTrayTests/DeviceDisplayTests.cs`

**Interfaces:**
- Consumes: `DrainEstimator.Observe/TimeLeft`, `BatteryHistoryStore` (Tasks 1–2).
- Produces: `DeviceDisplay.ToolTip(..., TimeSpan? timeLeft = null)` (new last parameter); `LogiDevice.TimeLeft` (`TimeSpan?`, observable, notifies `ToolTipString`).

- [ ] **Step 1: Write the failing tests:**
  - `Tip_OnBattery_WithTimeLeft` → `"G703 LIGHTSPEED, 60% · ~36 h left"` (timeLeft 36 h).
  - `Tip_UnderAnHour` → `"G703 LIGHTSPEED, 4% · <1 h left"` (40 min).
  - `Tip_Charging_IgnoresTimeLeft` → unchanged charging text.
  - `Tip_Stale_IgnoresTimeLeft` → `"…, 60% · last seen 2 h ago"` with no "left".
- [ ] **Step 2:** Run. Expected: FAIL (no parameter).
- [ ] **Step 3:** Add the parameter (hours rounded to whole: `~{h:f0} h left`); add `TimeLeft` to `LogiDevice` and pass it in `ToolTipString`.
- [ ] **Step 4:** Wire: register `new BatteryHistoryStore(BatteryHistoryStore.DefaultPath)` as a singleton in `App.xaml.cs`; inject into `LogiDeviceCollection`. In `OnUpdateMessage`, after `UpdateState`, when `device.IsNative`: `var h = store.Get(device.DeviceId); if (DrainEstimator.Observe(h, msg.batteryPercentage, msg.powerSupplyStatus, msg.updateTime, maxGap)) store.Save(); device.TimeLeft = DrainEstimator.TimeLeft(h, msg.batteryPercentage);` with `maxGap = TimeSpan.FromSeconds(PollPeriod + RetryTime * 3)`.
- [ ] **Step 5:** Build (0 warnings) and run the suite. Expected: PASS.
- [ ] **Step 6:** Commit.

### Task 4: Publish and run

- [ ] **Step 1:** Publish both apps (Standalone profile, `-p:PublishDir=..\bin\Release\publish\win-x64\standalone-net10\`) after Luiz closes the tray.
- [ ] **Step 2:** Luiz runs it: tooltip unchanged until the first 5% drop; then `~N h left`; `battery-history.json` exists; after a charge, unplugging shows an estimate at once; after a restart the history is still there.
