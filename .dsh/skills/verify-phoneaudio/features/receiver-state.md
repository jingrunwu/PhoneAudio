# Start and stop the A2DP receiver

Start puts the Windows A2DP Sink into its enabled state and asks Windows to open the connection to the bonded iPhone. PhoneAudio shows the layers separately: StartAsync enabled (`接收服务`), OpenAsync connection (`连接`), and the media stream (`媒体流`). Stop ends the receiver. Errors and retries stay visible in the app.

## Sub-features

- `receiver-start` enables the A2DP sink and starts the OpenAsync attempt.
- `receiver-connection` indicates whether Windows opened the connection, independently of StartAsync.
- `receiver-stream-state` indicates whether phone media is actually being received, independently of the connection state.
- `receiver-stop` ends the receiver and returns the UI to stopped.
- `receiver-error` surfaces failed connection attempts and retry state.

## How to get to it (user POV)

- In the main window, choose `启用并接收` to start and `停止接收` to stop.
- Read the `接收服务（StartAsync）`, `连接（OpenAsync）`, and `媒体流（实际音频）` rows in the status card.
- The tray menu offers the same start/stop action and a `显示主窗口`/`退出` menu (manual; the UI helper does not drive tray icons).
- The app does not auto-start on launch in the baseline data directory: the user must press `启用并接收`.

## Driving it with linked-ui.ps1

Preconditions:

- The helper launched a fresh instance and `doctor` exits 0; no other PhoneAudio/Linked process exists.
- A bonded iPhone is present and its Bluetooth is on, and the device-discovery feature shows it with `startButtonEnabled=True`.
- `AutoConnectOnLaunch` is false in the fresh data directory (the default); the receiver is currently stopped.
- A person is available to observe the connection; the helper does not click anything on the iPhone.

- **Start the receiver.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 start`. Expected stdout: `started name before='启用并接收' after='停止接收'`. Then run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 status`; expected `statusValue1=已启用（StartAsync 成功）` and `startButton=停止接收`. The connection row may briefly show `正在打开（OpenAsync…）`; this is not success or failure yet.
- **Confirm the connection opened.** Repeat `status` until `statusValue2=已打开（Opened）`, then read the app log:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
$log = Get-ChildItem (Join-Path $state.dataDir 'logs') -Filter 'linked-*.jsonl' | Sort-Object Name | Select-Object -Last 1
Select-String -Path $log.FullName -Pattern '"kind":"(open-result|connection-opened|open-retry)"' | Select-Object -Last 8
```

Expected: an `open-result` with a successful status, followed by `connection-opened`. If status stays not-opened or the log shows failed `open-result` entries, the receiver started but the connection did not open; do not mark it passed.

- **Observe the media state separately.** With the receiver open and the phone connected but not playing, expected `statusValue3=等待手机播放音频`. With real phone playback expected `statusValue3=正在接收手机音频`; complete that proof with the phone-audio feature, not here.
- **Stop the receiver.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 stop`. Expected stdout: `stopped name='启用并接收'`. Then `status` must show `startButton=启用并接收`, `statusValue1=未启用`, `statusValue2=未打开`, `statusValue3=无音频流`; the log should contain `engine-stop-requested`/`engine-stopped` (and `streaming-end` if audio was running). Stop may take a moment while capture releases.
- **Capture proof.** Save before/after `status` outputs, the filtered log lines, and a screenshot into `.dsh\runs\verify-phoneaudio-<runId>\`. Do not confuse a successful label flip with a successful connection.

## Gotchas

- `start` succeeds when the button label flips; that only proves the click path. A usable receiver requires `statusValue2=已打开（Opened）` and a successful `open-result`/`connection-opened` pair in the log. StartAsync success alone is not a connection.
- If the iPhone is off, out of range, or not connected, OpenAsync can fail (previously observed error `UnknownFailure`, extended error `0x8007001F`: the device is not functioning). The app may auto-retry; do not treat retries as success until a successful open occurs.
- Both `OpenAsync` and capture startup can span seconds (and capture startup was observed near 30 seconds when the phone was idle). Poll; do not use a single immediate status snapshot as a verdict.
- The start button's accessible name changes with its visible text. Use `start`/`stop` (or `status`) and never identify the state by a hard-coded `click startButton` label check.
- If `AutoConnectOnLaunch` is true in an existing data directory, the app may already be running; baseline verification uses a fresh helper-created data directory where it is false. The helper can toggle checkboxes (`startWithWindowsCheck`, `autoConnectCheck`, `autoReconnectCheck`) with `toggle -Id <AutomationId>`; do not repair baseline state by hand-editing settings.
- The helper cannot drive the tray menu's start/stop; a tray-menu-only proof is manual and must be labeled as such.
- A hidden-to-tray window makes `status`/`doctor` refuse with `CANNOT RUN`; that is not a receiver failure. Restore the window or use the tray feature.
- Stop the verification instance only through the helper's `cleanup`; never stop the user's own PhoneAudio/Linked process.
