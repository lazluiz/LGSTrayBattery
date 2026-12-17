# Arctis Nova 7P battery Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The native helper reads the SteelSeries Arctis Nova 7P's battery from its dongle and
posts it to the tray, the same way it posts Logitech readings.

**Architecture:** The helper adds a second hidapi hotplug watch for VID `0x1038`. A matching
interface gets an `ArctisDevice`. It polls the dongle with the `0xB0` status query every 60 s,
parses the reply with the pure `ArctisReplies.Parse`, and posts the existing `InitMessage`,
`UpdateMessage` and `SourceLostMessage` through `HidppManagerContext.SignalDeviceEvent`. The tray
and the IPC layer don't change.

**Tech Stack:** .NET (C#), hidapi via the existing `LGSTrayHID.HidApi` bindings, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-16-arctis-nova-battery-design.md`

> **Changed during execution (the spec is current):** the poll is every 10 s, not 60 s;
> charging at 100% stays CHARGING (the headset has no full state); each query first drains
> reports already queued on the handle; the tray saves battery history at most once a minute.

## Global Constraints

- Only PID `0x22A1`, on interface number 3 with usage page `0xFFC0`. Its name is "Arctis Nova 7P".
- Query: a 65-byte write `00 B0 00…` (report id 0 plus 64 bytes), then read a 64-byte reply.
- Reply: byte 0 = `0xB0`, byte 2 = battery %, byte 3 = status (`3` on battery, `1` charging,
  `0` headset off). All other bytes are ignored.
- Poll every 60 s. This is fixed, not `PollPeriod`. Retry after a failed read after `RetryTime`.
- `DeviceType.Headset`, `hasBattery = true`, `batteryMVolt = 0`, and a source key of the form
  `"steelseries:" + containerId`.
- `Native.Enabled` and `DisabledDevices` (a substring match on the name) apply as they do for
  HID++ devices.
- Never crash the helper: every failure is logged through `HelperLog` and skipped.
- Builds and tests run through the slot: `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run
  --kind test -- dotnet test LGSTrayTests --filter "FullyQualifiedName~Arctis"`.

## Review Focus

1. **Headset off when the helper starts** (dongle plugged in): nothing is announced until the
   first reading with status 1 or 3. The tray must never show a device with a stale % it never
   read live. → Task 2, `NotAnnouncedUntilFirstOnlineReading`.
2. **GG is polling the same interface:** the read can return GG's reply rather than ours. Skip
   any report that doesn't start with `0xB0`, reading up to 5 reports before giving up. → Task
   2, `SkipsForeignReportsBeforeB0`.
3. **Headset stays off for hours:** post `SourceLostMessage` once when it goes off, not on every
   poll. → Task 2, `OffPostsSourceLostOnce`.
4. **Dongle pulled out mid-poll:** after `Dispose`, no further reads and no messages. → Task 2,
   `DisposedDevicePostsNothing`.
5. **Garbage reply** (a % over 100, or an unknown status such as 2): rejected, and nothing is
   posted. → Task 1 parser tests.

---

### Task 1: Reply parser and model table

**Files:**
- Create: `LGSTrayHID/Arctis/ArctisReplies.cs`, `LGSTrayHID/Arctis/ArctisModels.cs`
- Test: `LGSTrayTests/ArctisRepliesTests.cs`

**Interfaces:**
- Produces:
  - `public enum ArctisState { Off, OnBattery, Charging }`
  - `public readonly record struct ArctisReading(ArctisState State, int Percent)`
  - `public static class ArctisReplies { public const byte StatusCommand = 0xB0; public static ArctisReading? Parse(ReadOnlySpan<byte> reply); public static PowerSupplyStatus ToPowerStatus(ArctisReading r); }`
  - `public static class ArctisModels { public const ushort VendorId = 0x1038; public static string? Name(ushort productId); public static bool IsStatusInterface(ushort productId, int interfaceNumber, ushort usagePage); }`

- [ ] **Step 1: Write the failing tests** (`ArctisRepliesTests`), using the probe's real replies:
  - `Parse_OnBattery`: `b0 03 49 03 64 01` → `(OnBattery, 73)`
  - `Parse_Charging`: `b0 03 4b 01 64 00` → `(Charging, 75)`
  - `Parse_Off`: `b0 02 4b 00 64 64 00 00 01` → `(Off, 0)`. The % is not trusted when the headset is off.
  - `Parse_Rejects`: `[]`, `[b0 03 49]` (shorter than 4 bytes), `[c0 03 49 03]` (wrong command),
    `[b0 03 65 03]` (101%), `[b0 03 49 02]` (unknown status) → each returns `null`
  - `ToPowerStatus`: OnBattery → `DISCHARGING`, `(Charging, 75)` → `CHARGING`, `(Charging, 100)` → `FULL`
  - `Name(0x22A1)` → `"Arctis Nova 7P"`, `Name(0x2202)` → `null`
  - `IsStatusInterface(0x22A1, 3, 0xFFC0)` → true. Each of these is false: `(0x22A1, 5, 0xFF00)`,
    `(0x22A1, 4, 0x000C)` and `(0x2202, 3, 0xFFC0)`.
- [ ] **Step 2: Run the tests and confirm they fail.** Run the Global Constraints test command.
  Expected: build error, because `ArctisReplies` doesn't exist yet.
- [ ] **Step 3: Implement both classes** in namespace `LGSTrayHID`, as `public` (the tests use
  public types, like `HidppReplies`). `Name` reads a `Dictionary<ushort, string>` with one entry.
- [ ] **Step 4: Run the tests and confirm they pass.** Same command. Expected: all `Arctis*` tests pass.
- [ ] **Step 5: Commit** both files and the test, staged by name (`feat: parse Arctis Nova status replies`).

### Task 2: ArctisDevice, polling and state transitions

**Files:**
- Create: `LGSTrayHID/Arctis/ArctisDevice.cs`
- Test: `LGSTrayTests/ArctisDeviceTests.cs`

**Interfaces:**
- Consumes: `ArctisReplies.Parse`, `ArctisReplies.ToPowerStatus`, `ArctisModels.Name`
- Produces:
  - `public interface IArctisTransport : IDisposable { bool Write(byte[] report); byte[]? Read(int timeoutMs); }`.
    The real implementation, `HidArctisTransport(nint handle)`, sits in the same file and wraps
    `HidWrite`, `HidReadTimeOut` (64 bytes, 1000 ms; a non-positive return becomes `null`) and
    `HidClose`.
  - `public sealed class ArctisDevice : IDisposable`
    - `public ArctisDevice(IArctisTransport transport, string identifier, string name, string sourceKey, Action<IPCMessageType, IPCMessage> publish, IEnumerable<string> disabledTags)`
    - `public bool Disabled { get; }`: true when the name contains any of the disabled tags
    - `public bool PollOnce()`: one query, then posts whatever the result calls for. Returns
      whether a valid reply arrived.
    - `public Task PollAsync(CancellationToken ct)`: calls `PollOnce`, then waits 60 s after a
      success or `RetryTime` after a failure, until cancelled or disposed
    - `public string Identifier { get; }`, `public string SourceKey { get; }`
    - `public static string MakeIdentifier(string? serial, Guid containerId)`: returns
      `"ss-" + serial` when the serial isn't empty, otherwise `"ss-" + containerId.ToString("N")`

`PollOnce` behaviour:
- It writes the query, then reads up to 5 reports until one starts with `0xB0`.
- On the first reading with status `OnBattery` or `Charging`, it posts `INIT`
  (`InitMessage(id, name, true, DeviceType.Headset)`) once, followed by `UPDATE`.
- Each later reading with status `OnBattery` or `Charging` posts `UPDATE`
  (`UpdateMessage(id, pct, ToPowerStatus, 0, now, sourceKey: SourceKey)`).
- A reading of `Off` posts `SOURCE_LOST` (`SourceLostMessage(id, SourceKey, now)`) only on the
  change from on to off, and only if the device was announced.
- A failed write, no `0xB0` reply, or a `Parse` that returns null posts nothing and returns false.
- When the device is `Disabled` or disposed, it posts nothing and returns false.

- [ ] **Step 1: Write the failing tests** with a fake transport (a queue of replies plus a log of
  writes) and a list that collects published messages:
  - `FirstOnlineReading_PostsInitThenUpdate`: reply `b0 03 49 03` → messages `[Init(Headset, "Arctis Nova 7P"), Update(73, DISCHARGING, sourceKey "steelseries:…")]`. The write was 65 bytes, starting with `00 B0`.
  - `NotAnnouncedUntilFirstOnlineReading`: `Off`, then `Off` → no messages. Then `OnBattery` → Init, Update.
  - `OffPostsSourceLostOnce`: `OnBattery`, `Off`, `Off`, `Charging` → Init, Update, SourceLost, Update(CHARGING). Exactly one SourceLost.
  - `SkipsForeignReportsBeforeB0`: reads `c0 …`, `d1 …`, then `b0 03 49 03` → Init and Update with 73. Six foreign reports in a row → `PollOnce` returns false, nothing posted.
  - `FailedWriteOrTimeout_PostsNothing`: `Write` returns false → false, no messages. `Read` returns null → false.
  - `DisabledDevicePostsNothing`: tags `["Nova 7P"]` → `Disabled` is true, and `PollOnce` posts nothing.
  - `DisposedDevicePostsNothing`: after `Dispose()`, `PollOnce` returns false, there are no writes, and the transport is disposed.
  - `MakeIdentifier`: serial `"ABC"` → `"ss-ABC"`. Serial null or `""` → `"ss-"` plus 32 hex characters of the container id.
- [ ] **Step 2: Run the tests and confirm they fail.** Expected: build error, because `ArctisDevice` doesn't exist yet.
- [ ] **Step 3: Implement `ArctisDevice` and `HidArctisTransport`.** Serialise `PollOnce` with a
  lock, because the poll loop and `ForceBatteryUpdates` can both call it. `Dispose` cancels the
  loop and disposes the transport, inside the same lock so no read can run on a closed handle.
  `RetryTime` comes from `GlobalSettings.settings.RetryTime`.
- [ ] **Step 4: Run the tests and confirm they pass.** Expected: all `Arctis*` tests pass.
- [ ] **Step 5: Commit** the class and its tests (`feat: poll Arctis Nova battery and report state changes`).

### Task 3: Wire it into the helper, and test it end to end with the headset

**Files:**
- Modify: `LGSTrayHID/HidppManagerContext.cs`, `README.md`

**Interfaces:**
- Consumes: `ArctisModels.VendorId`, `ArctisModels.IsStatusInterface`, `ArctisModels.Name`,
  `ArctisDevice`, `HidArctisTransport`, `ArctisDevice.MakeIdentifier`

- [ ] **Step 1: Hotplug.** In `Start`, register a second pair of callbacks for
  `ArctisModels.VendorId` (an arrived callback with `HID_API_HOTPLUG_ENUMERATE`, and a left
  callback). Keep both delegates in fields, like `_arrivedCallback`, so the GC can't collect them.
  - The arrived callback filters with `IsStatusInterface(ProductId, InterfaceNumber, UsagePage)`
    and queues the path. Use its own queue item kind so it never reaches `InitDevice`'s HID++
    path. Initialisation runs on the existing queue thread.
  - Init opens the path and reads the container id with `HidWinApiGetContainerId`. It reads the
    serial with `Marshal.PtrToStringUni((nint)SerialNumber)`, which has to be copied in the
    callback like the path. It then builds an `ArctisDevice` with source key
    `"steelseries:" + containerId`, `publish = SignalDeviceEvent`, and
    `GlobalSettings.settings.DisabledDevices`. Store it in a `ConcurrentDictionary<string, ArctisDevice>`
    keyed by path, and start `PollAsync` with `SafeTask.Run`.
- [ ] **Step 2: Unplug.** In the left callback, if the path is in the Arctis dictionary, remove
  it, post `SourceLostMessage(device.Identifier, device.SourceKey, now)`, and `Dispose` the device.
  The Logitech `DeviceLeft` path stays as it is.
- [ ] **Step 3: Refresh now.** `ForceBatteryUpdates` also calls `PollOnce()` on every Arctis
  device (in `Task.Run`, because `PollOnce` blocks on the read).
- [ ] **Step 4: README.** Under Features, add one line saying the native helper also reads the
  SteelSeries Arctis Nova 7P (dongle `1038:22A1`) battery.
- [ ] **Step 5: Run the full test suite and build the solution.** Run
  `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run --kind test -- dotnet test LGSTrayTests`
  and `… --kind solution -- dotnet build LGSTrayBattery.sln -c Release`.
  Expected: every test passes, and the build has 0 errors.
- [ ] **Step 6: End-to-end test with the real headset** (`/e2e-test`). Run the Debug tray from the
  branch, with GG still running, and check each item:
  - (a) "Arctis Nova 7P" shows with the same % as GG and the headset icon.
  - (b) Plug in the charging cable, then "refresh now": the tray shows charging.
  - (c) Turn the headset off, then refresh: the tray shows "last seen" and keeps the last %.
  - (d) Turn it on again: the tray is live again.
  - (e) Pull the dongle out: the tray shows "last seen". Plug it back in: the same device id
    comes back, not a duplicate.
  - (f) `http://localhost:12321/` lists the headset.
  Take a screenshot of the tooltip for each state.
- [ ] **Step 7: Commit** (`feat: read SteelSeries Arctis Nova 7P battery in the native helper`),
  then push and open a PR whose E2E section has the screenshots.
