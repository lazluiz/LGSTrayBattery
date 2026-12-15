# Reliable device tracking across cable plug/unplug

Date: 2026-12-14. Status: draft, awaiting approval.

## Intent

Luiz uses LGSTray to watch the battery of a Logitech G703 (Lightspeed receiver), charging it from
a USB cable plugged into the same PC. After plugging or unplugging the cable the tray stops
tracking: on the last occurrence it showed 13% through an hour of charging and for hours after,
with no sign that anything was wrong. The tray icon has to be something he can trust without
thinking about it: right number, right charging state, and an honest signal when it doesn't know.

## What happens today (evidence)

The app is two processes: `LGSTray.exe` (WPF tray, `LGSTrayUI` + `LGSTrayCore`) and a helper
`LGSTrayHID.exe` that talks HID++ to Logitech devices and sends `INIT`/`UPDATE` messages over
MessagePipe IPC.

Windows' Application log shows the helper crashing four times in ~16 s on 2026-12-14 12:43:54–12:44:10
(and the same on 2026-12-08 01:45:54–01:47:06), every time with:

```
System.IndexOutOfRangeException at LGSTrayHID.HidppDevices.SetUp()
  at HidppDevices.SetDevLong  (HidppDevices.cs:91)
  at HidppManagerContext.InitDevice (HidppManagerContext.cs:84)
```

After the fourth fast failure `LGSTrayHIDManager` stops restarting the helper for good
(`fastFailCount > 3 → break`, "Notify user?" left as a comment). The tray keeps showing the last
value it received. At the time of writing `LGSTray.exe` is running and `LGSTrayHID.exe` is not.

Causes found in the code:

1. **Unchecked empty replies.** `SetUp()` sends the receiver query "number of paired devices"
   (`WriteRead10`, 1 s timeout) and indexes `ret[2]` without checking length. On timeout the reply
   is `[]` → `IndexOutOfRangeException`. The exception escapes an `async` lambda on a raw `Thread`
   (effectively `async void`) and kills the process. Same pattern elsewhere: `InitAsync` indexes
   replies (`GetParam`) of `WriteRead20` calls that can return empty.
2. **No direct (wired) device support.** With the cable in, the G703 drops its wireless link and
   enumerates as its own USB HID++ device. A directly connected HID++ 2.0 device answers at device
   index `0xFF`; the helper only treats a connection as a receiver (queries it, then pings indices
   1–6). The wired connection never answers the receiver query → crash (cause 1), and even without
   the crash it would find nothing. This is why "charging" was never shown.
3. **Reconnect handling.** When the receiver announces a device (HID++ 1.0 `0x41`, link up), a new
   `HidppDevice` replaces the old one and starts a new infinite polling loop; the old loop is never
   stopped. Link-down announcements are ignored. `InitAsync` gives up silently if the device doesn't
   answer three consecutive pings in its first ten, and nothing retries.
4. **Shared state without locks.** `HidppManagerContext`'s dictionaries are touched by the hidapi
   hotplug callbacks and the init thread concurrently. `DeviceLeft` only finds a container by the
   first interface path registered. A container that re-arrives while its old `HidppDevices` is
   still mapped hits `ReadOnlyException` in `SetDevShort/SetDevLong` (another process killer).
5. **Slow and silent.** On success the battery is polled every `pollPeriod` (600 s). Battery-change
   notifications the device broadcasts on its own are dropped (only `0x41` is handled; everything
   else goes to a 5-slot reply channel). The UI has no notion of a reading being old.

## Goals

- **G1 — the helper never dies from a device.** No device, connection, timeout or malformed reply
  can terminate `LGSTrayHID.exe`. Every reply is length-checked before use; every per-connection
  task has its own exception boundary that logs and schedules a retry.
- **G2 — wired devices are tracked.** A Logitech HID++ connection that is not a receiver is treated
  as a direct device at index `0xFF`: same feature discovery, same battery features, same
  identifier (serial / unit-model id) as over the receiver.
- **G3 — one device, one icon, across connections.** The G703 over the receiver and over the cable
  produce the same `Identifier`, so the tray keeps one icon and only its data source changes.
- **G4 — reconnects recover by themselves.** Link down (receiver `0x41` with link-not-established,
  or the wired connection leaving) stops that device's polling. Link up starts a fresh setup with
  retries until it succeeds or the link goes down again. At most one polling loop per device per
  connection, ever.
- **G5 — changes show up quickly.** Battery-change notifications from the device (unsolicited
  reports for the battery feature in use, `0x1000`/`0x1001`/`0x1004`) trigger an immediate update,
  and a connection change (cable in or out) triggers an immediate read. Target: the tray shows
  "charging" within ~15 s of plugging in, and the unplugged state within ~30 s of unplugging.
- **G6 — the tray is honest when it doesn't know.** A device whose source is lost, or whose last
  reading is too old, is shown as stale: dimmed/greyed icon, tooltip "last seen <relative time>".
  Applies when the helper is down too.
- **G7 — the tray never gives up on the helper.** `LGSTrayHIDManager` keeps restarting a crashed
  helper with growing delays (capped), instead of stopping after four fast failures.

## Non-goals

- Updating the project (.NET 10, package upgrades, hidapi update, CI). That's the next, separate
  design; this change stays on the current stack (net8.0) so the two are reviewable apart.
- The G Hub source (`GHubManager`) and the HTTP server, beyond what G6 needs from shared models.
- New settings UI. Existing `appsettings.toml` keys keep their meaning.
- Devices other than the G703 get no new features, but must keep working (see anti-goals).

## Anti-goals (failure even if it "works")

- A confident percentage that is wrong or old with nothing marking it so.
- Hammering the device: retries and pings must back off; no tight loops (battery drain, CPU).
- Breaking receivers with several devices, or devices that were tracked before this change.
- Fixing the symptom only (e.g. catching the exception and carrying on with a half-set-up device).

## Constraints

- Windows only; .NET 8 for now; bundled `libhidapi/hidapi.dll` and its hotplug API stay.
- No test project exists. HID I/O can't run in CI, so the logic must be separable from I/O to be
  unit-tested: reply parsing and validation, link-state transitions, retry/backoff timing,
  staleness, and the helper-supervisor policy.
- Final proof is on real hardware: Luiz's G703 on his PC, plugged and unplugged (see Verification).
- IPC is between two processes always shipped together, so message contracts may change, in both
  at once.

## Approaches considered

1. **Targeted fixes to the current helper — chosen.** Fix each cause above in place: guarded
   replies, per-connection exception boundaries, direct-device support, link-state handling,
   notification handling, supervisor backoff, staleness in the UI. Smallest change that fixes what
   was hit; keeps the parts that work; each fix is testable on its own.
2. Rewrite connection handling as a per-connection state machine (found → setting up → tracking →
   lost). Cleaner, but roughly three times the work and it replaces mostly working code. Revisit
   only if the update project shows the connection code is holding it back.
3. Read batteries from G Hub instead. Reliable, but requires G Hub running, which defeats the
   purpose of the app.

## Decided

- Approach 1 (Luiz).
- Fix first, update the project after, as a separate piece of work (proposed by Claude; Luiz
  continued on that basis).
- Charging is from the PC's USB, so wired tracking is in scope (Luiz).
- **Charging display rule** (Luiz): while charging, the icon shows a charging symbol and no number.
  Hovering shows the current charge reading, alongside the level when it was plugged in. Claude's
  call on wording: when the reading comes from voltage (`0x1001`, the G703's feature), the charging
  current inflates it, so the tooltip marks it as an estimate, e.g. "Charging · ~62% now (est.) ·
  13% when plugged in". A device reporting a real percentage (`0x1000`/`0x1004`) shows it unmarked.
  When the device reports full, the icon shows full.

## Calls made by Claude (open to correction)

- Staleness is computed in the tray, not the helper, so it also covers a dead helper. A device is
  stale when its source reported it lost, or when no update arrived within
  `pollPeriod + retryTime × 3` (default 630 s).
- A new IPC message tells the tray a device's source was lost (identifier + time), so the tray can
  mark it stale immediately rather than waiting for the timeout.
- Supervisor backoff: 1 s, doubling, capped at 60 s; reset after the helper has run 5 minutes.
- Setup retry backoff per device: 2 s, doubling, capped at 60 s, while its link is up.
- Logging: helper failures are written somewhere Luiz can read after the fact (a small rolling log
  file next to the executables, or the Event Log), so the next problem isn't diagnosed from crash
  reports only.
- Add an xUnit test project for the pure logic.
- A device can have several sources (receiver link, cable). The "source lost" message carries a
  source key, and a device turns stale only when every source it had is lost, whatever order the
  cable's arrival and the receiver's link-down reach the tray in.
- Staleness applies to devices from the native helper only. G Hub devices only send updates on
  change, so a timeout would grey them out falsely; they are exempt and `GHubManager` doesn't change.
- The helper sends an UPDATE on every successful poll, changed or not, so "last seen" stays true.
  (`UpdateBattery`'s `forceIpcUpdate` check is inverted today: forcing an update suppresses it.)
- The identifier format does not change: selected icons are saved by identifier
  (`Settings.Default.SelectedDevices`), and changing the format would silently drop them. If the
  G703's cable and receiver identifiers turn out to differ, the helper maps both to the receiver's
  identifier; it doesn't invent a new format.
- The plan starts with a hardware discovery step on Luiz's machine (needs him to plug and unplug
  the cable). It records the wired G703's USB PID, the HID++ collections each connection exposes,
  the device index it answers at, its identifier over each path, and its battery feature. G2's
  design follows what that step finds, including whether requests must go over long reports only.

## Hardware seen so far

Wireless (2026-12-14): LIGHTSPEED receiver `VID_046D&PID_C539`. Its HID++ interface is `MI_02`,
with three vendor-defined collections (`COL01`–`COL03`: short, long and very long reports). The
receiver also exposes a Windows Dynamic Lighting (LampArray) node; it isn't used here. The wired
listing is pending the discovery step.

## Left to the builder

- How a connection is classified as receiver vs direct device (product id list, interface
  descriptors, or probing — probing must not crash on silence).
- Exact structure of the guards and exception boundaries, and how unsolicited reports are routed
  away from the request/reply channel.
- What the stale icon looks like, within "clearly dimmed, same shape".

## Verification

- Unit tests for the pure logic listed under Constraints, including the exact empty-reply case from
  the crash log.
- On the real G703, with the built app:
  1. Start wireless → icon shows the correct percentage.
  2. Plug the cable into the PC → "charging" within ~15 s, one icon (not two).
  3. Leave it charging → the tray follows the charging display rule (see Decided).
  4. Unplug → back on the receiver, discharging state within ~30 s.
  5. Repeat 2–4 three times → still tracking; one helper process; no new crash entries in the
     Application log.
  6. Kill `LGSTrayHID.exe` → icon goes stale, helper restarts, icon recovers.
  7. Turn the mouse off for longer than the stale threshold → icon shows stale with "last seen".
