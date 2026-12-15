# .NET 10 and package update

Date: 2026-12-15. Status: approved (Luiz). Size: small change.

## Intent

The app targets .NET 8, out of support since November 2026, with packages from 2023–24
(one a 2023 beta). Bring it up to date so it keeps getting fixes and builds on the SDK Luiz has
(10.0.401), without changing what the app does.

## Decided (Luiz)

- Approach 1: everything to the latest version, one branch, one commit per group.
- Target .NET 10 (LTS, supported to November 2028).
- Merge when done, then a build for him to run.

## Approaches considered

1. **Everything to latest on one branch, a commit per group — chosen.** Each group is built and
   tested before the next, so a break points at its group.
2. Conservative: .NET 10 and Microsoft libraries only; the majors later. Keeps the beta and old
   majors.
3. .NET 11. Shorter support, another SDK to install.

## What changes

1. All projects `net8.0`/`net8.0-windows` → `net10.0`/`net10.0-windows`; publish profiles; the
   nightly workflow's `dotnet-version`. Microsoft.Extensions.* and System.* packages to latest.
2. MessagePack 2.5 → 3.1.12 with MessagePipe 1.8.2. MessagePipe 1.8.2, its latest, requires
   MessagePack ≥ 3.1.4 and is compiled against v3 types that 4.x removed, so 3.1.12 (the newest
   v3, still receiving security fixes) is the latest it can run on.
3. Hardcodet.NotifyIcon.Wpf 1.1 → 2.0.1.
4. Microsoft.Windows.CsWin32 0.3.49-beta → 0.3.371.
5. CommunityToolkit.Mvvm, Websocket.Client, Newtonsoft.Json, the test packages to latest.

## Calls made by Claude

- "Latest" includes Microsoft.Extensions.* 11.0.1: it targets net10.0, so it runs on the .NET 10
  runtime. Cost if wrong: pin back to 10.x.
- Message round-trip tests for `InitMessage` and `UpdateMessage` join the existing
  `SourceLostMessage` one before the MessagePack upgrade, as its guard.

## Non-goals

hidapi, replacing EmbedIO, the battery-life estimate (follows this), PR #1's deferred minors.

## Verification

Build and the full test suite after each group; one fresh review of the whole branch; a
standalone publish; the HTTP endpoint (`localhost:12321`) answers; Luiz runs it on the G703
(icon, tooltip, numeric mode, charging, helper restart after kill).
