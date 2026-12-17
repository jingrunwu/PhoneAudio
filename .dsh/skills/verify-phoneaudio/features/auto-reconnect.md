# Recover after a phone disconnect

When the Bluetooth link to the iPhone drops, PhoneAudio keeps the receiver enabled, surfaces the failed connection, retries, and opens the connection again when the phone comes back. The user should not have to press `启用并接收` again or restart the app.

## Sub-features

- `reconnect-retain` keeps the receiver enabled after the phone connection closes.
- `reconnect-error` shows a failed-open/retry error while the phone is unavailable.
- `reconnect-retry` retries opening the connection without user action.
- `reconnect-resume` returns to an opened/streaming state when the phone reconnects.

## How to get to it (user POV)

- Start the receiver and leave the app running. The `断线后自动重连` checkbox is checked by default.
- Turn Bluetooth off on the iPhone (or take the phone out of range) to close the connection; watch the connection row and error label.
- Turn Bluetooth back on (or return) and reconnect the iPhone output to `My-PC`; the app should open the connection again on its own.
- Switch the `断线后自动重连` checkbox off to stop automatic retries; the checkbox reflects the app's `AutoReconnect` setting and the helper can toggle it with `toggle -Id autoReconnectCheck`.

## Driving it with linked-ui.ps1

Preconditions:

- Helper instance launched and `doctor` exits 0; `start` was used and `statusValue2=已打开（Opened）` before the interruption.
- Auto-reconnect is on in the device's app data directory (default `AutoReconnect: true` in `settings.json`; verify with the command below).
- A person can turn the iPhone's Bluetooth off/on and, if needed, reselect `My-PC`. The helper has no iPhone control.
- Do not close PhoneAudio while testing; auto-reconnect requires the app to remain running.

- **Read the baseline.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 status` and confirm `statusValue1=已启用（StartAsync 成功）`, `statusValue2=已打开（Opened）`; run `Get-Content (Join-Path ((Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json).dataDir) 'settings.json') -Raw` and expect `"AutoReconnect": true`. Save the baseline.
- **Have the user break the link.** Tell the user: "Turn Bluetooth off on the iPhone (or take it out of range) until the computer reports the connection closed; tell me when it's off." Do not stop the app or click `停止接收`. Wait until the observation below changes.
- **Observe the closed/retry state.** Run `status`; the connection row must no longer be `已打开（Opened）`. Read the app log:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
$log = Get-ChildItem (Join-Path $state.dataDir 'logs') -Filter 'linked-*.jsonl' | Sort-Object Name | Select-Object -Last 1
Get-Content -LiteralPath $log.FullName -Tail 40
```

Expected: a `connection-closed` event and, if the phone stays away, `open-retry`/failed `open-result` entries while the receiver remains enabled. Use `snapshot -Out ...` if the UI error label text is needed; the status card's `连接（OpenAsync）` row demonstrates the layered failure.
- **Have the user restore the link.** Tell the user: "Turn Bluetooth back on (or come back with the phone) and reconnect the iPhone audio output to My-PC; keep it near the computer and tell me when it's on." Then poll `status` and the log. Expected within a few minutes (observed ~4 minutes after a failed period): a successful `open-result`, `connection-opened`; `statusValue2=已打开（Opened）`. If media is playing, expect `streaming-start` and `statusValue3=正在接收手机音频`; silence before playback is not a reconnect failure.
- **Prove no manual restart.** Confirm the same PID is still running (helper `doctor` okay), the Start button stayed in its running state (no new `ui-enable` in the log), and the new `connection-opened` follows the closed/retry events. Save the relevant log lines and `status` outputs.

## Gotchas

- Do not simulate a disconnect by killing or restarting PhoneAudio or by clicking Start; that tests restart behavior, not automatic reconnect. This feature requires a real phone-side link loss.
- `OpenAsync` can fail for several minutes before recovering; earlier runs showed retries roughly every 7–8 seconds and recovery after a few minutes. Set a generous wait and check the log rather than assuming immediate success.
- The iPhone may need Bluetooth retoggled or the output reselected to `My-PC` before the link returns. That user step is part of the recovery; record it.
- Auto-reconnect applies only while PhoneAudio is running and the receiver is enabled. If the app was closed or the receiver stopped, do not expect retries; restart the baseline in that case.
- The helper can toggle `断线后自动重连` via `toggle -Id autoReconnectCheck`; `status` prints its Toggle value and `settings.json` also holds the setting. If it is false in the data directory, the precondition is unmet; do not claim auto-recovery.
- A `connection-opened` without `streaming-start` proves reconnect only; to prove audio resumed, pair it with the phone-audio feature and user confirmation.
- Check that the recorded window still matches the same instance (`doctor`) before concluding; never confuse a new run with recovery. The user's own instance must not be used.
