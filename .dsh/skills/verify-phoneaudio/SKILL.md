---
name: verify-phoneaudio
description: "Verify PhoneAudio, the single-user Windows 11 WinForms A2DP receiver for iPhone (repository directory Linked): launch the desktop UI from an empty data directory, drive it through UI Automation, and capture screenshots, logs, and loopback evidence. Use when testing, re-verifying, or debugging this repo's real app behavior."
---

# Verify PhoneAudio

PhoneAudio is a Windows 11 desktop app that receives iPhone A2DP media audio into the computer's default multimedia output (normally headphones). The app does not control the iPhone: a person must play audio on the iPhone and select the computer (My-PC) in iPhone Control Center. The primary harness is `scripts\linked-ui.ps1` (PowerShell 7 + Windows UI Automation). All paths below are relative to the repository root `C:\path\to\PhoneAudio`; internal namespaces, `%LOCALAPPDATA%\Linked`, and `linked-*.jsonl` log names are retained from the project's earlier name.

Read `features\README.md` and the matching feature file before driving. A checked-in feature that was known to be manual-only is labeled as such; never report a manual or unexecuted path as verified.

## Launch

Requirements: .NET SDK 7 (the project targets `net7.0-windows10.0.19041.0`), PowerShell 7 with `UIAutomationClient`/`UIAutomationTypes`, and the NAudio package restorable from NuGet. A real iPhone that is already paired/bonded is needed only for the features that observe or use it.

1. Make sure no `PhoneAudio` or legacy `Linked` process is running. The app is single-instance and the helper refuses to launch while either name exists; if the user's own instance is running, ask before stopping it. Never kill it by process name.
2. Build the current sources and require a clean result (zero warnings/errors):

```powershell
dotnet build .\src\Linked\Linked.csproj -c Release --nologo
```

If the build reports MSB3061 for a locked output (previously `Linked.exe`/`Linked.dll`, now `PhoneAudio.exe`/`PhoneAudio.dll`), an old instance still holds those files; do not drive a build whose output could not be replaced.

3. Launch a fresh verification instance from an empty data directory:

```powershell
pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch
```

The helper creates `.dsh\runs\linked-ui-<timestamp>-<guid6>\data`, starts `PhoneAudio.exe --data-dir <that directory>`, and records the process and data directory in `.dsh\runs\linked-ui-state.json`. Ready means the command exits 0 and prints `launch OK`, `pid=...`, `window='PhoneAudio — iPhone 音频接收'`, `dataDir=...`, and `stateFile=...`, and the `startButton` AutomationId was found. A usable main window is now present; the Start button may still be disabled for a few seconds while the Bluetooth device scan finishes.

4. Confirm the instance with Doctor, then drive the feature. Teardown is the `cleanup` command under Cleanup below; run it after every completed or failed attempt.

Do not pass a non-empty `-DataDir` for baseline runs. The helper only accepts a directory it creates or an explicitly supplied directory; an explicit directory is the caller's data and is never deleted by cleanup.

## Doctor

Run this read-only check whenever the instance looks wrong and before attributing a failure to the app:

```powershell
pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor
```

Expected on a healthy owned instance: exit code 0 and output starting `doctor OK` with `pid=...`, `window='PhoneAudio — iPhone 音频接收'` (legacy `Linked*` titles are also accepted for old builds), `exe=...`, `fileVersion=0.1.0.0`, `productVersion=0.1.0`, `dataDir=...`, and `startedAtUtc=...`. The check confirms the recorded PID's start ticks and executable path, that its main window is usable, and that the title is ours. It refuses (`CANNOT RUN`, exit 2) when the process is gone, the window is hidden to the tray, the recorded start time/path does not match, or no run is recorded. A hidden-to-tray window is expected during tray testing; use the process checks in the tray feature rather than Doctor there. Cleanup removes only the recorded process; if an unowned `PhoneAudio`/`Linked` instance exists, launch is blocked and must be resolved with the user.

## Drive

Use only AutomationIds and harness actions; do not use screen coordinates or the legacy scratch helper `.probe\ui.ps1`.

Common commands (run from the repo root):

```powershell
pwsh -NoProfile -File .\scripts\linked-ui.ps1 status
pwsh -NoProfile -File .\scripts\linked-ui.ps1 snapshot -Out .\.dsh\runs\verify-phoneaudio-1\snapshot.json
pwsh -NoProfile -File .\scripts\linked-ui.ps1 screenshot -Out .\.dsh\runs\verify-phoneaudio-1\window.png
pwsh -NoProfile -File .\scripts\linked-ui.ps1 click -Id refreshButton
pwsh -NoProfile -File .\scripts\linked-ui.ps1 start
pwsh -NoProfile -File .\scripts\linked-ui.ps1 stop
```

Key controls and meanings:

- `startButton` has a live accessible name: `启用并接收` when stopped and `停止接收` when running. Use the `start`/`stop` actions rather than a blind `click`. `start` waits for the label to become `停止接收`; `stop` waits for `启用并接收`.
- Status value rows are the UI truth: `statusValue0` is the selected bonded iPhone, `statusValue1` is StartAsync (sink enable), `statusValue2` is OpenAsync (connection), `statusValue3` is the media stream, `statusValue5` is the capture endpoint, and `outputValue` is the actual default media output. The labels' visible text is their value.
- `deviceCombo`'s accessible name is the fixed label `已绑定 iPhone`, not the current selection; read `statusValue0` for the selected device. A single bonded iPhone is selected automatically.
- `autoReconnectCheck`, `autoConnectCheck`, and `startWithWindowsCheck` are checkboxes; `status` prints their Toggle states (for example `startWithWindowsCheckToggle=On`), and `toggle -Id <AutomationId>` switches them via UIA TogglePattern. **`startWithWindowsCheck` is not isolated by `-data-dir`**: it reads/writes the real `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\PhoneAudio` value. Back up the key, get the user's consent for the test, restore the user's chosen state, and treat actual Windows sign-in as a separate manual check.
- `start` only proves that the button changed label. A usable connection requires `statusValue2=已打开（Opened）` plus an `open-result` with `status=Success` and a `connection-opened` event in the app log. A button label and an OpenAsync call are not proof of sound.
- The iPhone is not controlled by any script. Feature files tell the user exactly what to tap/play; record the instruction and the user's confirmation in the transcript.

Read the app log through the data directory recorded by the helper:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
$log = Get-ChildItem (Join-Path $state.dataDir 'logs') -Filter 'linked-*.jsonl' | Sort-Object Name | Select-Object -Last 1
Get-Content -LiteralPath $log.FullName -Tail 40
```

Useful event kinds include `device-scan`, `ui-enable`, `sink-enabled`, `open-result`, `connection-opened`, `capture-endpoint-found`, `capture-started`, `streaming-start`, `streaming-end`, `connection-closed`, `capture-gap`, `engine-stopped`, `ui-hide-to-tray`, `ui-startup`. Unless a feature says it is a manual step, use the feature's exact commands and the helper's output. Each feature's recipe is the source of truth for its preconditions and end state.

## Evidence

Write each run's proof to a unique `.dsh\runs\verify-phoneaudio-<runId>\` directory, created before launch, e.g.:

```powershell
$runId = 'phoneaudio-1'
$ev = Join-Path (Get-Location) ".dsh\runs\verify-phoneaudio-$runId"
New-Item -ItemType Directory -Force -Path $ev | Out-Null
pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor | Tee-Object -FilePath (Join-Path $ev 'doctor.txt')
```

Capture, at minimum: the commands and exit codes, Doctor output, `status` before and after, a `snapshot` JSON, a window screenshot showing the PhoneAudio title, the relevant app log lines, and any user instruction/confirmation. Save those under the evidence directory. `runs\accept-<runId>\` is the acceptance script's durable evidence for audio (result JSON, analyzer JSON, LoopRec summary, WAV, filtered app log); audio WAVs stay in `runs\` because `*.wav` is gitignored and raw audio can contain private content.

Proof standards:

- Exercise the same user path a person would. Do not use internal setters, test-only entry points, fabricated audio, or synthetic audio injected into an endpoint. The WASAPI loopback recording is an acceptance witness only; it is not the product path.
- Capture the action and the resulting state; for UI evidence include an Automation snapshot and a screenshot with the PhoneAudio identity visible. For state changes include the corresponding app log event (for example `connection-opened` or `streaming-start`), not just the final screen or button label.
- For hearing, require a completed `scripts\acceptance-audio.ps1` run with real iPhone playback (non-silent 60-second capture) and an explicit user statement that the computer headphones were audible. The technical verdict does not prove audibility and cannot identify whether silent gaps came from phone-side pauses, track changes, or buffering; ask the user about gaps.
- For reconnect, require an observed real `connection-closed`/failed OpenAsync period and a later `connection-opened` with the app still running, without re-clicking Start or relaunching.
- For the startup checkbox, record the `status` Toggle value plus the registry value before and after, the app's `ui-startup` event, and evidence that the user's chosen state was restored. Actual next sign-in is a manual verification and must be reported separately.
- Skip only with the exact attempted command and unmet precondition recorded. Never mark a skipped entry point or an unexecuted check as passed; a feature's proof must name the entry point used. This repo's iPhone actions cannot be faked.
- Evidence survives cleanup: `.dsh\runs\verify-phoneaudio-*` and `runs\accept-*` are outside the helper-created app data directory.

## Cleanup

Teardown the instance this run started:

```powershell
pwsh -NoProfile -File .\scripts\linked-ui.ps1 cleanup
```

The helper reads `.dsh\runs\linked-ui-state.json`, verifies the recorded process by creation ticks and path, stops only that PID, deletes the app data directory only when the helper created it, and removes the state file. With `-KeepData` it leaves the app data directory for inspection. With no recorded state it prints `cleanup OK` and touches nothing. It never kills by process name and never removes `.dsh\runs\verify-phoneaudio-*` or `runs\accept-*`. The helper-created data directory includes the app's logs and settings; copy any log lines you need as evidence before cleanup. Always run cleanup after a failed iteration so the next launch is not blocked by a stale single-instance process. If a window is hidden to the tray, cleanup still works by recorded PID; Doctor and status will refuse until the window is restored.

## Helpers

- `scripts\linked-ui.ps1` — primary UI-automation harness. Actions: `launch`, `doctor`, `status`, `snapshot`, `screenshot`, `click`, `toggle`, `start`, `stop`, `cleanup`. Options include `-Exe`, `-DataDir`, `-StateFile`, `-Out`, `-Id` (default `startButton`), `-TimeoutSeconds` (default 30), and `-KeepData`. Example: `pwsh -NoProfile -File .\scripts\linked-ui.ps1 click -Id hideButton`; a checkbox uses `toggle -Id startWithWindowsCheck` (remember the HKCU side effect above). Exit codes: 0 success, 1 assertion/protocol failure, 2 cannot run. The harness refuses to launch while any `PhoneAudio` or `Linked` process exists.
- `scripts\acceptance-audio.ps1` — acceptance recording for real iPhone playback. It does **not** start/stop the app. Usage: `pwsh -NoProfile -File .\scripts\acceptance-audio.ps1 -Seconds 60 -RunId phoneaudio-audio-1 -DataDir <the helper's dataDir>`. It waits up to `-WaitForStreamingSeconds` (default 120). It launches the LoopRec tool, records the default multimedia endpoint, samples the app's CPU/memory, analyzes the WAV, and writes `result.json` under `runs\accept-<the RunId>`. The optional `-NoPrompt` skips its interactive reminder only when streaming has already been verified. Use the helper's recorded dataDir so logs are isolated.
- `tests\ui-accessibility.ps1` — focused regression check for the UIA accessible names and Start/Stop label transitions. Example: `pwsh -NoProfile -File .\tests\ui-accessibility.ps1`. It starts its own temporary instance and requires no other PhoneAudio/Linked process; it stops only its own PID and removes its temporary data unless `-KeepData`. It needs a bonded iPhone for the dynamic Start/Stop part and reports that dynamic check as skipped otherwise.
- `tools\LoopRec\LoopRec.csproj` and `tools\analyze_loopback.py` — lower-level acceptance tools wrapped by `acceptance-audio.ps1`. For a manual capture after building (`dotnet build .\tools\LoopRec\LoopRec.csproj -c Release --nologo`), run `dotnet .\tools\LoopRec\bin\Release\net7.0-windows10.0.19041.0\LoopRec.dll 5 .\runs\manual-rec`, then `python .\tools\analyze_loopback.py .\runs\manual-rec\loopback-default.wav`. LoopRec records the Windows default multimedia render endpoint and expects its 32-bit IEEE-float mix format; it fails loudly otherwise. Python needs numpy.
- Feature recipes live in `features\`: `device-discovery.md`, `receiver-state.md`, `phone-audio.md`, `auto-reconnect.md`, and `tray-background.md`. The startup checkbox and HKCU Run behavior are covered in `tray-background.md`.
