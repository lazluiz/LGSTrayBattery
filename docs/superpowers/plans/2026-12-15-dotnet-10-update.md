# .NET 10 Update Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move every project to .NET 10 and every package to its latest version without changing behaviour.

**Architecture:** No design change. One commit per package group, each built and tested before the next.

**Tech Stack:** .NET 10, WPF, MessagePipe + MessagePack, Hardcodet.NotifyIcon.Wpf, CsWin32, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-15-dotnet-10-update-design.md`

## Global Constraints

- Branch `chore/dotnet-10`; target `net10.0` / `net10.0-windows`.
- Test: `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run --kind test -- dotnet test LGSTrayTests` → all pass.
- Build: `sh ~/.claude/scripts/py ~/.claude/scripts/slot.py run --kind project -- dotnet build LGSTrayBattery.sln -c Release` → 0 errors, no new warnings from the upgrade.
- Behaviour unchanged: no edits beyond what an upgrade forces.

## Review Focus

- **Helper and tray IPC after the MessagePack upgrade:** both processes must still exchange INIT, UPDATE and SOURCE_LOST. Round-trip tests in Task 2.
- **Tray icon library 2.0:** icon shows, tooltip (rich and plain) shows, context menu works. Manual check in Task 6.
- **Publish:** the standalone single-file publish still produces `LGSTray.exe` and `LGSTrayHID.exe` with `hidapi.dll` and `appsettings.toml` beside them. Task 6.
- **CsWin32 stable:** the helper's power-throttling call still compiles and runs. Build in Task 4; runs in Task 6.

---

### Task 1: .NET 10 and Microsoft libraries

**Files:** all `*.csproj`, both `PublishProfiles/*.pubxml` per app, `.github/workflows/nightly-builds.yml`.

- [ ] **Step 1:** Change every `TargetFramework` (and the pubxml `TargetFramework`) from `net8.0` → `net10.0`, `net8.0-windows` → `net10.0-windows`; workflow `dotnet-version: 8` → `10`.
- [ ] **Step 2:** Update Microsoft.Extensions.*, System.Diagnostics.EventLog, System.Management to latest (11.0.1).
- [ ] **Step 3:** Build and test. Expected: 0 errors; all tests pass, reported as `net10.0`.
- [ ] **Step 4:** Commit.

### Task 2: MessagePack 3 and MessagePipe 1.8

**Files:** the projects referencing MessagePack/MessagePipe; `LGSTrayTests/MessageStructsTests.cs`.

- [ ] **Step 1:** Add round-trip tests `Init_RoundTripsThroughMessagePack` and `Update_RoundTripsAllFields` (deviceId, name, hasBattery, deviceType; percentage, status, mV, time, mileage, sourceKey). Run on the current versions: expected PASS (they guard the upgrade).
- [ ] **Step 2:** MessagePack → 3.1.12 (the latest MessagePipe 1.8.2 runs on: it is compiled against v3-only types), MessagePipe.* → 1.8.2. Fix what the compiler or MessagePack's analyzers require.
- [ ] **Step 3:** Build and test. Expected: every message test passes.
- [ ] **Step 4:** Commit.

### Task 3: Tray icon library 2.0

- [ ] **Step 1:** Hardcodet.NotifyIcon.Wpf → 2.0.1; fix compile breaks only.
- [ ] **Step 2:** Build and test; commit.

### Task 4: CsWin32 stable

- [ ] **Step 1:** Microsoft.Windows.CsWin32 → 0.3.371; adapt the call sites to the generated signatures.
- [ ] **Step 2:** Build and test; commit.

### Task 5: Remaining packages

- [ ] **Step 1:** CommunityToolkit.Mvvm, Websocket.Client, Newtonsoft.Json, Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio → latest.
- [ ] **Step 2:** `dotnet list LGSTrayBattery.sln package --outdated`. Expected: nothing left.
- [ ] **Step 3:** Build and test; commit.

### Task 6: Publish and run

- [ ] **Step 1:** Publish both apps with the Standalone profile. Expected: `LGSTray.exe`, `LGSTrayHID.exe`, `hidapi.dll`, `appsettings.toml` in the publish folder.
- [ ] **Step 2:** With Luiz's tray closed, start the published tray; query `http://localhost:12321/` (the HTTP controller's device list). Expected: an answer. Close it.
- [ ] **Step 3:** Luiz runs it on the G703: icon, tooltip, numeric mode, charging, helper restart after kill.
