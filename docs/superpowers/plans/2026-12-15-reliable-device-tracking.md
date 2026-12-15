# Reliable Device Tracking Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Keep the G703 tracked through cable plug/unplug, show charging honestly, and never let
the tray show a dead reading as live.

**Architecture:** Targeted fixes in place (spec approach 1). Logic that decides things (reply
validation, report routing, link state, backoff, source tracking, staleness, tooltip text) moves
into small pure classes with unit tests; the HID and WPF code calls them. A new IPC message,
`SourceLostMessage`, plus a `sourceKey` on `UpdateMessage`, let the tray know which connection a
reading came from and when it is gone.

**Tech Stack:** .NET 8 (`net8.0`, `net8.0-windows`), WPF, MessagePipe + MessagePack IPC, hidapi
(bundled `hidapi.dll`) over P/Invoke, xUnit (new).

**Spec:** `docs/superpowers/specs/2026-12-14-reliable-device-tracking-design.md`

## Global Constraints

- Stay on `net8.0` / `net8.0-windows` and current package versions; the update is a later project.
- Identifier format does not change (`serial` or `unitId-modelId`; `Settings.Default.SelectedDevices`).
- `appsettings.toml` keys keep their meaning; defaults `pollPeriod = 600`, `retryTime = 10`.
- Stale threshold: no update within `pollPeriod + retryTime × 3` seconds (630 s by default), or every
  source lost. Native devices only; G Hub devices are never stale.
- Supervisor backoff: 1 s, doubling, capped at 60 s; reset after the helper ran 5 minutes.
- Per-device setup retry: 2 s, doubling, capped at 60 s, while the link is up.
- Charging tooltip copy: `"<name> · Charging · ~<n>% now (est.) · <m>% when plugged in"`; drop
  `~` and ` (est.)` when the reading is not voltage-derived (`batteryMVolt <= 0`); drop the
  `when plugged in` part when that level is unknown. Full: `"<name> · Full"`. Stale suffix:
  `" · last seen <relative>"`.
- Helper log: `LGSTrayHID.log` next to the executable, rolled to `LGSTrayHID.log.1` at 1 MB.
- Builds and tests run through the machine's slot runner:
  `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run --kind test -- dotnet test LGSTrayTests`
  (and `--kind solution -- dotnet build LGSTrayBattery.sln -c Release` for the full build).
- Commits: feature branch `fix/reliable-device-tracking`, stage by path, signed, message ends with the
  `Co-Authored-By` trailer.

## Review Focus

- **Receiver with several paired devices** (mouse + keyboard on one Lightspeed/Unifying receiver):
  one device's link-down must not stop the other's tracking. Test in Task 4.
- **Cable plugged while the receiver still reports the link up** (order of events reversed): the
  device must not go stale and must not get two icons. Test in Task 6.
- **Rapid plug/unplug** (twice within the setup backoff): no orphaned polling loop survives a
  cancelled session. Test in Task 4.
- **Helper restarted while the tray holds devices:** devices go stale at once, then recover on the
  new helper's first update without duplicating icons. Test in Task 6.
- **Malformed or short HID++ 2.0 reply mid-setup** (e.g. feature enumeration returns `[]` for one
  index): setup fails and retries; it never records a half-built feature map. Test in Task 1.

---

### Task 0: Hardware discovery (needs Luiz, ~2 minutes)

No code. Records what Task 5 builds against.

- [ ] **Step 1: List Logitech devices with the cable unplugged**

Run (PowerShell): `Get-PnpDevice -PresentOnly | ? InstanceId -match 'VID_046D' | sort InstanceId | ft Class,FriendlyName,InstanceId -AutoSize`
Expected: matches the spec's "Hardware seen so far" (receiver `PID_C539`, HID++ on `MI_02` `COL01–03`).

- [ ] **Step 2: Ask Luiz to plug the G703's cable into the PC; wait 10 s; run the same command**

Record: the wired PID, its interfaces (`MI_xx`), and which vendor-defined collections exist
(`COL01` short, `COL02` long). Whether a short collection exists decides Task 5, Step 3.

- [ ] **Step 3: Ask Luiz to unplug; append both listings to the spec's "Hardware seen so far"; commit the spec**

---

### Task 1: Test project and guarded replies

Stops the crash in the log: no reply is indexed without a length check.

**Files:**
- Create: `LGSTrayTests/LGSTrayTests.csproj` (xUnit, `net8.0-windows`, references `LGSTrayHID`, `LGSTrayCore`, `LGSTrayPrimitives`)
- Modify: `LGSTrayBattery.sln` (add the project), `LGSTrayHID/LGSTrayHID.csproj` (`<InternalsVisibleTo Include="LGSTrayTests" />`)
- Create: `LGSTrayHID/HidppReplies.cs`
- Modify: `LGSTrayHID/Hidpp20.cs`, `LGSTrayHID/HidppDevices.cs` (`SetUp`), `LGSTrayHID/HidppDevice.cs` (`InitAsync`, `InitPopulateAsync`), `LGSTrayHID/Features/Battery1000.cs`, `Battery1001.cs`, `Battery1004.cs`
- Test: `LGSTrayTests/HidppRepliesTests.cs`

**Interfaces:**
- Produces: `Hidpp20.HasParams(int count) -> bool` (true when `Length >= 4 + count`);
  `static class HidppReplies` with
  `int? ParseReceiverDeviceCount(byte[] reply)` (valid only when `Length >= 6`, `reply[2] == 0x81`, `reply[3] == 0x02`; returns `reply[5]`),
  `bool TryParseFeatureIndex(Hidpp20 reply, out byte index)`,
  `bool TryParseFeatureId(Hidpp20 reply, out ushort featureId)`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void DeviceCount_EmptyReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([]));
[Fact] public void DeviceCount_ShortReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x81]));
[Fact] public void DeviceCount_ErrorReply_IsNull() => Assert.Null(HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x8F, 0x81, 0x02, 0x00, 0x00]));
[Fact] public void DeviceCount_Valid_ReturnsCount() => Assert.Equal(2, HidppReplies.ParseReceiverDeviceCount([0x10, 0xFF, 0x81, 0x02, 0x00, 0x02, 0x00]));
[Fact] public void FeatureId_EmptyReply_Fails() => Assert.False(HidppReplies.TryParseFeatureId((Hidpp20)Array.Empty<byte>(), out _));
[Fact] public void FeatureId_Valid() { Assert.True(HidppReplies.TryParseFeatureId((Hidpp20)new byte[] {0x10,1,1,0x1A,0x10,0x01,0}, out var id)); Assert.Equal(0x1001, id); }
```

- [ ] **Step 2: Create the test project, add it to the solution, run; expect a compile failure (`HidppReplies` not defined)**

Run: the slot `dotnet test LGSTrayTests` command from Global Constraints.

- [ ] **Step 3: Implement `HidppReplies` and `Hidpp20.HasParams`; use them at every call site**

`SetUp`: a null device count means "not a receiver that answered"; return without throwing (Task 5
takes it from there). `InitAsync`: any failed parse aborts setup by returning `false` (change
`InitAsync` to `Task<bool>`), and the feature map is built into a local dictionary and assigned only
when enumeration completed. Battery features return `null` unless `ret.HasParams(3)`.

- [ ] **Step 4: Run the tests; expect PASS**

- [ ] **Step 5: Add the Review Focus test, run, commit**

```csharp
[Fact] public void FeatureMap_EnumerationGap_LeavesMapUnset() // drive the extracted
// HidppDevice.BuildFeatureMap(IReadOnlyList<Hidpp20> replies) -> Dictionary<ushort, byte>?
// with one empty reply in the middle; assert null.
```
Add `internal static Dictionary<ushort, byte>? BuildFeatureMap(IReadOnlyList<Hidpp20> replies)` to
`HidppDevice` (index i → feature id of `replies[i]`) and use it from `InitAsync`.
Commit: `git add -- LGSTrayTests LGSTrayBattery.sln LGSTrayHID/LGSTrayHID.csproj LGSTrayHID/HidppReplies.cs LGSTrayHID/Hidpp20.cs LGSTrayHID/HidppDevices.cs LGSTrayHID/HidppDevice.cs LGSTrayHID/Features`

---

### Task 2: Exception boundaries, helper log, thread-safe registry

**Files:**
- Create: `LGSTrayHID/HelperLog.cs`, `LGSTrayHID/SafeTask.cs`, `LGSTrayHID/ContainerRegistry.cs`
- Modify: `LGSTrayHID/HidppManagerContext.cs`, `LGSTrayHID/HidppDevices.cs`, `LGSTrayHID/HidppDevice.cs`, `LGSTrayHID/Program.cs` (log unhandled exceptions via `AppDomain.CurrentDomain.UnhandledException` and `TaskScheduler.UnobservedTaskException`)
- Test: `LGSTrayTests/SafeTaskTests.cs`, `LGSTrayTests/ContainerRegistryTests.cs`, `LGSTrayTests/HelperLogTests.cs`

**Interfaces:**
- Produces:
  `static class HelperLog { void Init(string path, long maxBytes = 1_048_576); void Write(string message); void Error(string context, Exception ex); }` (thread-safe; rolls to `<path>.1`);
  `static class SafeTask { Task Run(Func<Task> work, string context); }` (runs on the thread pool, catches and `HelperLog.Error`s every exception, never rethrows);
  `sealed class ContainerRegistry` with
  `HidppDevices GetOrAdd(Guid containerId, string path, Func<HidppDevices> create)` (registers the path; if the existing entry is `Disposed`, replaces it),
  `HidppDevices? RemovePath(string path)` (returns the container's `HidppDevices` when its last path left, else `null`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task SafeTask_Throwing_DoesNotPropagate_AndLogs()   // Run(() => throw new InvalidOperationException("x"), "ctx"); log file contains "ctx" and "x"
[Fact] public void Registry_SecondInterface_SameContainer_SameInstance()
[Fact] public void Registry_RemoveFirstOfTwoPaths_ReturnsNull()
[Fact] public void Registry_RemoveLastPath_ReturnsContainer()
[Fact] public void Registry_ReArrivalAfterDispose_CreatesNew()           // dispose the old, GetOrAdd again -> different instance
[Fact] public void HelperLog_RollsAtLimit()                              // maxBytes = 100; write 200 bytes; <path>.1 exists, <path> < 100 bytes
```

- [ ] **Step 2: Run; expect compile failure**

- [ ] **Step 3: Implement the three classes; then replace in the helper**

Every `new Thread(async () => ...)` and fire-and-forget `Task.Run` in `HidppDevices`, `HidppDevice`
and `HidppManagerContext` becomes `SafeTask.Run(..., "<what>")`; the two `ReadThread`s keep dedicated
threads but their bodies are wrapped in `try/catch` that logs. `HidppManagerContext` drops its two
dictionaries for one `ContainerRegistry` (internally locked). `SetDevShort/SetDevLong` no longer
throw `ReadOnlyException`: a second set of the same handle type is logged and the new handle closed.
`Program.Main` calls `HelperLog.Init(Path.Combine(AppContext.BaseDirectory, "LGSTrayHID.log"))` first.

- [ ] **Step 4: Run the tests; expect PASS. Build the solution; expect 0 errors**

- [ ] **Step 5: Commit** (stage the files listed above by path)

---

### Task 3: Report routing

Separates replies from unsolicited reports so notifications stop being dropped into the reply channel.

**Files:**
- Create: `LGSTrayHID/HidppReportRouter.cs`
- Modify: `LGSTrayHID/HidppDevices.cs` (`ProcessMessgage` → uses the router)
- Test: `LGSTrayTests/HidppReportRouterTests.cs`

**Interfaces:**
- Produces:
  `enum ReportKind { Reply, DeviceConnection, DeviceEvent, Ignore }`;
  `readonly record struct DeviceConnection(byte DeviceIdx, bool LinkUp)`;
  `static class HidppReportRouter { ReportKind Classify(byte[] report); DeviceConnection? ParseConnection(byte[] report); }`
  Rules: `report[2] == 0x41` → `DeviceConnection` (`LinkUp = (report[4] & 0x40) == 0`);
  HID++ 2.0 with software id `== HidppDevices.SW_ID` or feature index `0x8F`/`0xFF` (error) → `Reply`;
  HID++ 2.0 with software id `0` → `DeviceEvent`; anything shorter than 4 bytes → `Ignore`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void LinkUp()   { var c = HidppReportRouter.ParseConnection([0x10,0x01,0x41,0x04,0x00,0x8A,0x40]); Assert.Equal(new DeviceConnection(1, true), c); }
[Fact] public void LinkDown() { var c = HidppReportRouter.ParseConnection([0x10,0x01,0x41,0x04,0x40,0x8A,0x40]); Assert.Equal(new DeviceConnection(1, false), c); }
[Fact] public void OurReply()        => Assert.Equal(ReportKind.Reply,       HidppReportRouter.Classify([0x11,0x01,0x06,0x0A,0x0F,0xA0,0x00]));
[Fact] public void BatteryBroadcast()=> Assert.Equal(ReportKind.DeviceEvent, HidppReportRouter.Classify([0x11,0x01,0x06,0x00,0x0F,0xA0,0x00]));
[Fact] public void Truncated()       => Assert.Equal(ReportKind.Ignore,      HidppReportRouter.Classify([0x10,0x01]));
```

- [ ] **Step 2: Run; expect compile failure**
- [ ] **Step 3: Implement the router; `ProcessMessgage` writes only `Reply` to the channel and raises `event Action<DeviceConnection>? ConnectionChanged` / `event Action<byte deviceIdx, byte featureIndex>? DeviceEventReceived` on `HidppDevices`**
- [ ] **Step 4: Run; expect PASS**
- [ ] **Step 5: Commit**

---

### Task 4: Device sessions — one polling loop, link state, retries

**Files:**
- Create: `LGSTrayHID/Backoff.cs`, `LGSTrayHID/DeviceSessions.cs`
- Modify: `LGSTrayHID/HidppDevice.cs` (polling loop takes a `CancellationToken`; `UpdateBattery` always sends; fix inverted `forceIpcUpdate`), `LGSTrayHID/HidppDevices.cs` (owns a `DeviceSessions`; subscribes to its own `ConnectionChanged`/`DeviceEventReceived`)
- Test: `LGSTrayTests/BackoffTests.cs`, `LGSTrayTests/DeviceSessionsTests.cs`

**Interfaces:**
- Consumes: `DeviceConnection`, `ReportKind` (Task 3); `SafeTask` (Task 2).
- Produces:
  `sealed class Backoff(TimeSpan initial, TimeSpan max) { TimeSpan Next(); void Reset(); }`;
  `sealed class DeviceSessions(Func<byte, CancellationToken, Task> runSession)` with
  `void LinkUp(byte deviceIdx)` (cancels any running session for that index, starts a new one through `SafeTask.Run`),
  `void LinkDown(byte deviceIdx)` (cancels it),
  `void StopAll()`,
  `int ActiveCount { get; }`.
  `runSession` for a device = setup with `Backoff(2 s, 60 s)` retries until `InitAsync` returns
  `true` or the token is cancelled, then the poll loop until cancelled.
  On `LinkDown` and on `StopAll` for a device that had an identifier, the helper sends
  `SourceLostMessage` (Task 6 defines it; this task calls a placeholder `OnSourceLost(string identifier)`
  hook that Task 6 wires).
  `HidppDevice.UpdateBattery()` publishes on every successful read.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Backoff_Sequence() // initial 2s, max 60s: 2,4,8,16,32,60,60
[Fact] public void Backoff_ResetStartsOver()
[Fact] public async Task LinkUpTwice_CancelsFirstSession()      // first session observes cancellation; ActiveCount == 1
[Fact] public async Task LinkDown_StopsOnlyThatDevice()         // LinkUp(1); LinkUp(2); LinkDown(1) -> session 2 still running   (Review Focus: multi-device receiver)
[Fact] public async Task RapidUpDownUp_LeavesOneSession()       // Up, Down, Up within ms -> exactly one live, two cancelled      (Review Focus: rapid plug/unplug)
```

- [ ] **Step 2: Run; expect compile failure**
- [ ] **Step 3: Implement `Backoff` and `DeviceSessions`; wire them in `HidppDevices`**

`ProcessMessgage`'s old "always replace and start a thread" path is removed; link-up and the
initial enumeration in `SetUp` both go through `DeviceSessions.LinkUp`. A `DeviceEvent` whose
feature index equals the device's battery feature index triggers `UpdateBattery()` at once.
`HidppDevices.Dispose` calls `StopAll()`.

- [ ] **Step 4: Run; expect PASS; build the solution**
- [ ] **Step 5: Commit**

---

### Task 5: Direct (wired) devices

**Files:**
- Modify: `LGSTrayHID/HidppDevices.cs` (`SetUp`), `LGSTrayHID/HidppManagerContext.cs` (`InitDevice`)
- Create: `LGSTrayHID/ConnectionKind.cs`
- Test: `LGSTrayTests/ConnectionKindTests.cs`

**Interfaces:**
- Consumes: `HidppReplies.ParseReceiverDeviceCount` (Task 1), `DeviceSessions` (Task 4).
- Produces: `enum ConnectionKind { Receiver, Direct, Unknown }`;
  `static ConnectionKind ConnectionKindRules.Classify(int? receiverDeviceCount, bool pingAt0xFFAnswered)`
  (count not null → `Receiver`; else ping answered → `Direct`; else `Unknown`). `Direct` connections
  run one session at device index `0xFF` and never send receiver (HID++ 1.0 `0xFF`-register) queries
  after classification. The source key for a reading is `"recv:<containerId>"` or `"wired:<containerId>"`.

- [ ] **Step 1: Write the failing tests** — the three `Classify` cases above.
- [ ] **Step 2: Run; expect compile failure**
- [ ] **Step 3: Implement; in `SetUp`, after the guarded receiver query returns null, `Ping20(0xFF, 300, false)`; `Unknown` is logged and retried with `Backoff(2 s, 60 s)` up to 5 tries, then left idle until the container re-arrives.**

If Task 0 showed the wired G703 has **no** short collection: `SetUp` must also run when only the long
handle is set, and `Ping20`/`WriteRead20` take the handle to use; on long-only connections, requests
are 20-byte reports with report id `0x11`. If it has both, nothing extra.

- [ ] **Step 4: Run tests; expect PASS; build**
- [ ] **Step 5: Hardware check with Luiz.** Run the Debug `LGSTrayHID` (console) with the tray closed; plug the cable.
  Expected console: `Direct` classification, `G703 LIGHTSPEED Ready`, the identifier, a battery feature found.
  Unplug, re-plug into the receiver path: the receiver session prints the **same identifier**.
  If the identifiers differ, stop: the spec says map to the receiver's identifier; bring the two
  values back to Luiz before writing the mapping.
- [ ] **Step 6: Commit**

---

### Task 6: IPC sources and helper supervision

**Files:**
- Modify: `LGSTrayPrimitives/IPC/MessageStructs.cs`, `LGSTrayHID/HidppDevice.cs`, `LGSTrayHID/HidppDevices.cs`, `LGSTrayCore/Managers/LGSTrayHIDManager.cs`, `LGSTrayUI/LogiDeviceCollection.cs`
- Create: `LGSTrayCore/Managers/RestartPolicy.cs`, `LGSTrayCore/DeviceSources.cs`
- Test: `LGSTrayTests/RestartPolicyTests.cs`, `LGSTrayTests/DeviceSourcesTests.cs`, `LGSTrayTests/MessageStructsTests.cs`

**Interfaces:**
- Produces:
  `IPCMessageType.SOURCE_LOST` (value 3);
  `[MessagePackObject] class SourceLostMessage(string deviceId, string sourceKey, DateTimeOffset time) : IPCMessage` with `[Union(2, typeof(SourceLostMessage))]`; `deviceId == "*"` means every native device;
  `UpdateMessage` gains `[Key(6)] string sourceKey = ""` (G Hub leaves it empty);
  `sealed class RestartPolicy { TimeSpan NextDelay(TimeSpan lastRunDuration); }` (1 s doubling to 60 s; reset when `lastRunDuration >= 5 min`);
  `sealed class DeviceSources { void Seen(string sourceKey); void Lost(string sourceKey); void LoseAll(); bool AllLost { get; } }` (empty key is ignored; `AllLost` is false until a source was seen).
  `LGSTrayHIDManager` subscribes to `SOURCE_LOST` and republishes; when the helper process exits it
  publishes `SourceLostMessage("*", "*", now)`, then waits `RestartPolicy.NextDelay(...)` and restarts,
  forever (the `fastFailCount` break is removed).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Restart_Backoff() // durations 1s each: 1,2,4,8,16,32,60,60
[Fact] public void Restart_ResetsAfterLongRun() // after NextDelay(TimeSpan.FromMinutes(5)) -> 1s
[Fact] public void Sources_CableBeforeReceiverDown_NotAllLost() // Seen(recv); Seen(wired); Lost(recv) -> false   (Review Focus: reversed order)
[Fact] public void Sources_BothLost_AllLost()
[Fact] public void Sources_LoseAll_ThenSeen_Recovers()            // (Review Focus: helper restart)
[Fact] public void SourceLost_RoundTripsThroughMessagePack()     // serialize as IPCMessage, deserialize, same fields
```

- [ ] **Step 2: Run; expect compile failure**
- [ ] **Step 3: Implement; helper sends `sourceKey` on every update and `SourceLostMessage` from the Task 4 hook and from `DeviceLeft`; `LogiDeviceCollection` handles `SourceLostMessage` by calling `Lost`/`LoseAll` on each matching native device (state lives on `LogiDevice`, Task 7)**
- [ ] **Step 4: Run; expect PASS; build**
- [ ] **Step 5: Commit**

---

### Task 7: Stale and charging display in the tray

**Files:**
- Create: `LGSTrayCore/DeviceDisplay.cs`
- Modify: `LGSTrayCore/LogiDevice.cs`, `LGSTrayUI/LogiDeviceViewModel.cs`, `LGSTrayUI/LogiDeviceCollection.cs` (30 s re-evaluation timer on the dispatcher), `LGSTrayUI/BatteryIconDrawing.cs`, `LGSTrayUI/LogiDeviceIcon.xaml.cs` (redraw on `IsStale` change)
- Test: `LGSTrayTests/DeviceDisplayTests.cs`

**Interfaces:**
- Consumes: `DeviceSources` (Task 6), `NativeDeviceManagerSettings` (`PollPeriod`, `RetryTime`).
- Produces on `LogiDevice`: `bool IsNative`, `DeviceSources Sources`, `double? PluggedInPercentage`
  (set to the last discharging percentage when status turns `CHARGING`, cleared when it turns
  `DISCHARGING`), `bool IsStale` (observable; recomputed on update, on source loss and by the timer),
  `ToolTipString` built by `DeviceDisplay`.
  `static class DeviceDisplay` with
  `bool IsStale(bool isNative, bool allSourcesLost, DateTimeOffset lastUpdate, DateTimeOffset now, int pollPeriod, int retryTime)`,
  `string Relative(TimeSpan age)` (`"just now"` < 1 min, `"N min ago"` < 1 h, `"N h ago"` < 1 day, else `"N d ago"`),
  `string ToolTip(string name, double percentage, PowerSupplyStatus status, int batteryMVolt, double? pluggedIn, bool stale, DateTimeOffset lastUpdate, DateTimeOffset now)`.

- [ ] **Step 1: Write the failing tests** (copy from Global Constraints, exact strings)

```csharp
[Fact] public void Stale_GHubNever()           => Assert.False(DeviceDisplay.IsStale(false, true, T0, T0.AddHours(5), 600, 10));
[Fact] public void Stale_At631s()              => Assert.True (DeviceDisplay.IsStale(true, false, T0, T0.AddSeconds(631), 600, 10));
[Fact] public void Fresh_At629s()              => Assert.False(DeviceDisplay.IsStale(true, false, T0, T0.AddSeconds(629), 600, 10));
[Fact] public void Stale_AllSourcesLost()      => Assert.True (DeviceDisplay.IsStale(true, true, T0, T0, 600, 10));
[Fact] public void Tip_ChargingVoltage()       => Assert.Equal("G703 LIGHTSPEED · Charging · ~62% now (est.) · 13% when plugged in", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 62, CHARGING, 4050, 13, false, T0, T0));
[Fact] public void Tip_ChargingReal_NoPlug()   => Assert.Equal("MX Keys · Charging · 62% now", DeviceDisplay.ToolTip("MX Keys", 62, CHARGING, -1, null, false, T0, T0));
[Fact] public void Tip_Full()                  => Assert.Equal("G703 LIGHTSPEED · Full", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 100, FULL, 4180, 13, false, T0, T0));
[Fact] public void Tip_StaleDischarging()      => Assert.Equal("G703 LIGHTSPEED, 54% · last seen 3 h ago", DeviceDisplay.ToolTip("G703 LIGHTSPEED", 54, DISCHARGING, 3900, null, true, T0, T0.AddHours(3)));
```

- [ ] **Step 2: Run; expect compile failure**
- [ ] **Step 3: Implement `DeviceDisplay`; wire `LogiDevice`; draw**

Charging: `DrawIcon` already uses the `Charging` bitmap; `DrawNumeric` draws `"⚡"` instead of the
number. Stale: both draw paths render through an `ImageAttributes` colour matrix with alpha `0.4`
(same shape, dimmed). `DEBUG` builds keep appending `LastUpdate` to the tooltip.

- [ ] **Step 4: Run; expect PASS; build Release**
- [ ] **Step 5: Commit**

---

### Task 8: End-to-end on the real G703 (needs Luiz)

- [ ] **Step 1: Publish locally** with the existing `publish.py` (or `dotnet publish` with `Standalone.pubxml`) into a scratch folder; close the installed `D:\Tools\LGSTrayBattery\LGSTray.exe`; start the built one.
- [ ] **Step 2: Run the spec's Verification 1–7 with Luiz**, recording for each: what the tooltip said, timing, and `Get-Process LGSTrayHID`. Step 5 also checks the Application log has no new `LGSTrayHID` entries since the start time (`Get-WinEvent` filter used during the investigation).
- [ ] **Step 3: Attach the results to the PR description's "E2E test" section; open the PR as draft.**
