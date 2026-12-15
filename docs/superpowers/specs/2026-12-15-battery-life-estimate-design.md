# Battery-life estimate

Date: 2026-12-15. Status: draft, awaiting approval. Size: small change. To be built after the
project update (.NET 10, packages), as agreed.

## Intent

Luiz wants the tray to say how long the mouse will last, so he knows at a glance whether it gets
through the day or needs charging. The estimate comes from how long the device takes to lose 5%
in use, learned per device and kept across charges and restarts, so it's available as soon as he
unplugs, not hours later.

## Decided (Luiz)

- Estimate from the time a 5% drop takes.
- Learned per device and saved to a file, so charging doesn't reset it and the next full charge
  is predicted from the start.
- Only time in use counts: never time while the PC is off or asleep.
- Approach 1 (below): count only short gaps between readings.

## Approaches considered

1. **Count only short gaps between readings — chosen.** The tray gets a reading at least every
   `pollPeriod` while a device is reachable; time between two consecutive readings counts only
   when the gap is within the stale threshold (`pollPeriod + retryTime × 3`, 630 s by default).
   One rule excludes sleep, shutdown, the tray not running and the mouse switched off. Works only
   for devices read by the native helper; G Hub devices (updates on change only) get no estimate.
2. Pause on Windows suspend/resume events. Exact for sleep and works for G Hub, but misses
   shutdown, tray-not-running and mouse-off, each needing its own handling.
3. Both. Covers G Hub at the cost of 2.

## Behaviour

- **Measuring.** While a native device is discharging, the tray keeps an anchor: the level it
  started from and the use time accumulated since. Each reading adds the gap since the previous
  reading if that gap is within the threshold. When the level reaches anchor − 5 or lower, the use
  time is recorded as one sample, scaled to hours per 5 points when the drop was larger, and the
  anchor moves to the current reading. A drop with no counted use time (the first reading after
  a long gap is already 5 lower) records nothing and only moves the anchor.
- **Wobble.** Voltage-derived levels bounce by a point or two. A reading 2 or more above the
  anchor moves the anchor up and restarts its use time; anything between anchor − 4 and anchor + 1
  changes nothing. (Restarting on a 1-point rise started drops at the top of a wobble and measured
  3–4 real points as 5, reading 20–40% low.)
- **Charging.** A charging or full reading ends the current anchor without recording a sample
  (the partial drop is discarded); saved samples are kept. A new anchor starts at the next
  discharging reading.
- **Estimate.** Hours left = level ÷ 5 × the average of the device's last 10 samples. None until
  the device has at least one sample.
- **Shown** in the tooltip while on battery, after the level: `G703 LIGHTSPEED, 60% · ~36 h left`
  (`<1 h left` under an hour). Not shown while charging, full or stale.
- **Saved** to `%LOCALAPPDATA%\LGSTray\battery-history.json`, keyed by device identifier: the
  last 10 samples (with when each was recorded) and the current anchor, so a restart mid-drop
  continues it (the downtime is a long gap and doesn't count). Written whenever a reading changes
  the history, so the use time counted so far survives too. A missing or unreadable file means no
  history, never a crash.

## Calls made by Claude (open to correction)

- Average of the last 10 samples; gap threshold equal to the stale threshold; file location;
  tooltip wording; the wobble and charging rules above; scaling larger drops to 5 points; not
  recording a drop with no use time; saving on every changed reading.

## Non-goals

- Charge-time estimates ("full in 40 min").
- G Hub devices; the HTTP endpoint; any new settings or UI beyond the tooltip.

## Verification

- Unit tests for the estimator: gaps over the threshold not counted, sample recorded at a 5%
  drop, wobble rules, charging discards the partial drop and keeps samples, average of last 10,
  persistence round trip, corrupt file treated as empty.
- On the G703: after a first 5% drop the tooltip shows hours left; after a charge, unplugging shows
  an estimate straight away; after a restart the history is still there.
