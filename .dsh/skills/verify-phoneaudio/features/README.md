# PhoneAudio verification map

This directory is the maintained source for verifying the user-facing behavior of PhoneAudio (repository directory `Linked`). Read this index before driving the app, then use the matching feature file as the recipe.

## Baseline preconditions

- Work from the repository root `C:\path\to\PhoneAudio` with PowerShell 7, the .NET SDK that targets `net7.0-windows10.0.19041.0`, and Python with numpy (for `tools\analyze_loopback.py`).
- Build the current sources with `dotnet build .\src\Linked\Linked.csproj -c Release --nologo`; require zero errors/warnings and a current `PhoneAudio.exe`. No `PhoneAudio` or `Linked` process may already be running (one shared single-instance mutex).
- Every run starts with `pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch` followed by `pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor`. The helper creates a fresh data directory, records the process in `.dsh\runs\linked-ui-state.json`, and refuses any unowned running instance.
- A person must be available for anything that touches the iPhone (play, Control Center output selection, Bluetooth off/on, leaving/returning with the phone). No script in this repo controls the iPhone. Record the exact instructions given.
- Features that produce sound require Windows' default multimedia output to be the headphones the user wants (the seeded machine default was `耳机 (Realtek(R) Audio)`), not muted, and an iPhone that is bonded and Bluetooth-connected. The app follows the Windows default output; it does not switch it. Re-read `status` rows rather than assuming the seeded names.
- Seeded environment values (not universal): iPhone display name `iPhone`, Bluetooth address `64:BD:6D:BD:AB:F6`, A2DP sink capture endpoint `麦克风 (iPhone A2DP SNK)`. Verify them from `statusValue0`/`statusValue5` before relying on them.
- One helper-owned instance at a time. Clean up any previous verification run before launching another; close the user's own instance only with permission. Never drive an instance this run did not launch.

## Driving conventions

- Run commands from the repo root. Treat every command as literal; keep quotes, paths, and AutomationIds unchanged.
- Launch, doctor, UI actions, evidence capture, and cleanup go through `scripts\linked-ui.ps1`. The legacy scratch helper `.probe\ui.ps1` is not part of this map and must not be used.
- Prefer stable handles. Controls are addressed by AutomationId: `deviceCombo`, `refreshButton`, `startButton`, `statusValue0`–`statusValue3`, `statusValue5`, `outputValue`, `autoReconnectCheck`, `autoConnectCheck`, `startWithWindowsCheck`, `hideButton`, `logsButton`, etc. Use the helper's `status`, `snapshot`, `screenshot`, `click`, `toggle`, `start`, and `stop` actions.
- Read state from `status` and the app log, not from button names alone. Use the `start`/`stop` actions for receiver transitions; they wait for the button label to flip.
- App log files are `linked-*.jsonl` inside the helper's `dataDir\logs` (the legacy internal name is retained). `settings.json` inside the same `dataDir` uses `AutoReconnect`/`AutoConnectOnLaunch` PascalCase keys.
- The helper can toggle TogglePattern checkboxes via `toggle -Id <AutomationId>` (`autoReconnectCheck`, `autoConnectCheck`, `startWithWindowsCheck`). ComboBox items are not driven; those paths require the real user UI. `startWithWindowsCheck` is user-global (the real HKCU Run entry), not isolated by `-data-dir`; get consent, back up the Run key, and restore the user's chosen state. Mark any remaining manual path as a gap instead of faking a click.
- Use a fresh evidence directory `.dsh\runs\verify-phoneaudio-<runId>\` for proof. For audio, use a fresh `-RunId`; the acceptance script writes `runs\accept-<runId>\`.

## Proof and skip reporting

- Record the feature ID and entry point used with every artifact. Save doctor/status output, snapshots, screenshots, the relevant app-log lines, and command exit codes.
- Capture the action and the resulting state. A UI proof includes an Automation snapshot and a screenshot with the `PhoneAudio` identity visible; a state-change proof includes the matching app log event.
- Exercise the real user path. Do not use internal setters or test-only endpoints, and do not inject or fabricate audio. The WASAPI loopback recording is an acceptance witness for real output, not a substitute for the product path.
- Hearing is proven only by a completed `scripts\acceptance-audio.ps1` run with real iPhone playback plus the user's explicit confirmation that the computer headphones were audible. The technical verdict alone does not prove audibility, and silence gaps may come from phone-side actions.
- For auto-reconnect, require a real closed/failed period followed by a later opened/streaming event with the app still running and without clicking Start or relaunching.
- Report an unreachable path with the attempted command and the unmet precondition. Do not report a skipped entry point or unexecuted check as verified through another path. A seed lacking a needed precondition fails that journey.
- Keep proof artifacts under `.dsh\runs\verify-phoneaudio-*` and `runs\accept-*`; cleanup must not remove them.

## Feature entry contract

Each feature file starts with an H1 title and one paragraph describing the user-visible behavior. It then uses exactly four H2 sections in this order.

1. `Sub-features` lists short IDs with one line for each behavior.
2. `How to get to it (user POV)` lists every user entry point.
3. `Driving it with <harness>` starts with `Preconditions:` and uses labeled bullets that pair each user action with an exact command and observable result.
4. `Gotchas` lists traps that can waste or invalidate a verification run.

Keep implementation details out of the map. Name only user paths, stable handles, required state, commands, and observable proof.

## Features

- [Bonded iPhone discovery and selection](./device-discovery.md) covers the iPhone selector, the 绑定 row, refresh, and bonded-only scope.
- [Start and stop the A2DP receiver](./receiver-state.md) covers the Start/Stop button, the layered StartAsync/OpenAsync/stream statuses, and errors.
- [Hear iPhone media on the computer headphones](./phone-audio.md) covers real phone playback, the actual output endpoint, loopback evidence, and user confirmation.
- [Recover after a phone disconnect](./auto-reconnect.md) covers connection loss, retry visibility, and automatic recovery.
- [Keep receiving while hidden in the tray and start with Windows](./tray-background.md) covers the window close/hide path, tray menu/restore, process survival, and the startup checkbox / HKCU Run registration.
