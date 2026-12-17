# Arctis Nova 7P battery in the tray: design

## Intent

Show the battery of Luiz's SteelSeries Arctis Nova 7P (wireless dongle) in LGSTray next to the
Logitech devices, so one tray covers his wireless batteries without opening SteelSeries GG. The
Aula F108 Pro keyboard is out of scope for now. Its protocol is undocumented.

## Goals / non-goals

- Goals: battery %, charging, and "last seen" when the headset is off or the dongle unplugged,
  with the same tray icon, tooltip, history, drain estimate and HTTP API as other devices.
- Non-goals: other SteelSeries models (the reader is keyed by PID, so adding one later means
  adding a probe), headset settings (sidetone, EQ), the keyboard, renaming "Logi" types.
- Anti-goal: anything that interferes with SteelSeries GG, which stays installed and running.

## What the probe established (2026-12-16, dongle `1038:22A1`, Windows names it "Arctis Nova 7")

Open the HID interface with interface number 3, usage page `0xFFC0`. Write the 64-byte output
report `00 B0 00…`, then read 64 bytes:

| state                     | reply                          |
|---------------------------|--------------------------------|
| on, on battery, GG 73%    | `b0 03 49 03 64 01 …`          |
| on, charging (75%)        | `b0 03 4b 01 64 00 …`          |
| off, dongle plugged in    | `b0 02 4b 00 64 64 00 00 01 …` |

- byte 0 echoes `B0`.
- byte 2 is the battery %. It was confirmed against GG at 73%. When the headset is off, byte 2
  keeps the last value, so the reader must ignore it then.
- byte 3 is the status: `3` on battery, `1` charging, `0` headset off.
- byte 1 is `3` when the headset is connected and `2` when it is off. Byte 3 already covers this.
- Bytes 4, 5 and 8 are unknown and are not used.
- Interface 5 (`0xFF00`) does not answer. GG was running throughout and the queries did not
  conflict with it.

## Approaches considered

- **A. Add it to the native helper (chosen by Luiz).** Register a second hidapi hotplug watch for
  VID `0x1038` next to Logitech's `0x046D`, and add an Arctis reader that posts the existing
  `InitMessage` / `UpdateMessage` / `SourceLostMessage`. Lost-device handling, crash isolation and
  the restart policy then cover the headset too.
- B. A new manager in the tray process: less code, but it would duplicate hotplug handling and run
  raw USB reads inside the UI process.
- C. Run HeadsetControl.exe and parse its output: this would ship a GPL binary, and it depends on
  their support for `22A1`.

## Design

- **Discovery:** `HidppManagerContext.Start` also registers arrived and left callbacks for
  `0x1038`. On arrival, only a known PID (`0x22A1`) on interface 3 with usage page `0xFFC0` is
  queued. Other SteelSeries interfaces are ignored. The Logitech path does not change.
- **Reader** (a new `ArctisDevice`, kept out of the HID++ classes): it parses a reply into
  (status, %). Parsing is a pure function with unit tests that use the three replies above.
- **Identity:** the device id is stable across replugs, built from the serial number if hidapi
  gives one, otherwise from the container id. The name is hard-coded per PID: `0x22A1` →
  "Arctis Nova 7P". Luiz decided this because the dongle's product string says "Arctis Nova 7".
  The type is `DeviceType.Headset`. `hasBattery` is true.
- **Polling:** every 10 s, as Luiz decided (first 60 s; changed to 10 s after the E2E run showed state changes lagging). This is fixed for the headset and separate from the
  native `PollPeriod`, because querying the dongle costs nothing. The reader also answers the
  tray's "refresh now" through `ForceBatteryUpdates`. Settings `Native.Enabled` and `DisabledDevices` apply as they do
  for Logitech devices.
- **States:** status 3 → discharging at byte 2's %. Status 1 → charging, at any % (the headset has no "full" state; at 100% on the cable GG also shows charging). Status 0
  → `SourceLostMessage` for the device's source, so the tray shows "last seen" with the last real
  reading. The next status 1 or 3 posts an update and the device is live again. Dongle unplugged
  → the hotplug left callback → `SourceLostMessage`.
- **Failure:** if a write fails, the read times out, or the reply doesn't start with `B0`, the
  reader logs it through `HelperLog` and skips that poll. It never crashes the helper.

## Left to the builder

The exact id format, the class layout inside `LGSTrayHID`, how the reader plugs into
`ContainerRegistry` (or sits beside it), and the test seams. The rest of the codebase's
conventions apply.
