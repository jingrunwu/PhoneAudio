# Keep receiving while hidden in the tray and start with Windows

PhoneAudio can hide its main window to the Windows notification area while the receiver stays alive. The tray menu offers `显示主窗口`, the receiver toggle (`启用并接收`/`停止接收`), and `退出`; double-clicking the tray icon restores the window. Hiding a running receiver must not stop phone playback. The main window also has an `开机自启` checkbox that adds or removes the current user's Run entry for PhoneAudio at Windows sign-in.

## Sub-features

- `tray-hide` hides the main window while the process and receiver remain alive.
- `tray-menu` offers show, start/stop, and exit actions from the tray icon.
- `tray-restore` brings the main window back on double-click.
- `tray-state` lets phone audio continue receiving while hidden.
- `startup-toggle` adds/removes the current user's Run entry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\PhoneAudio`) when `开机自启` is toggled; the checkbox reflects the registry value when the window opens.
- `startup-sign-in` launches the app after actual Windows sign-in when the entry exists (manual check).

## How to get to it (user POV)

- Choose `隐藏到托盘` in the main window, or close the window with its X button.
- Double-click the tray icon to show the main window again.
- Right-click the tray icon to choose `显示主窗口`, the receiver toggle, or `退出`.
- The window title and tray tooltip show the current receiver (not-running/waiting/streaming) state.
- In the main window, check or uncheck `开机自启`; the change takes effect at the next Windows sign-in. A checkbox change writes or removes the real per-user Run entry immediately.

## Driving it with linked-ui.ps1

Preconditions:

- Helper instance launched and `doctor` exits 0; the Start control is present.
- If proving background audio, the receiver was started, the phone is connected and playing, and the `connection-opened`/streaming preconditions of the phone-audio feature hold.
- A person is available for the tray-icon actions (double-click/right-click), because the UIA helper cannot drive the notification area.
- For the startup checkbox, get the user's consent and back up `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (for example with `reg export`); remember that `-data-dir` does not isolate this value.

- **Hide the window.** Check `status` first and save it, then run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 click -Id hideButton`. Expected stdout: `clicked id=hideButton name='隐藏到托盘'`. In the app log, expect a `ui-hide-to-tray` event.
- **Verify the process survived.** The window is now hidden, so `doctor` and `status` are expected to refuse with `CANNOT RUN`; that is not a failure. Confirm the recorded process is still alive:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
Get-Process -Id $state.pid | Select-Object Id, ProcessName, Responding
```

Expected: the recorded PID is still running (no exit). If the receiver was streaming before hiding, no `streaming-end`/`engine-stopped` event should appear merely because of the hide. To prove background audio, run the acceptance script while hidden (see phone-audio) and get the user's audible confirmation; it reads the same dataDir and does not need the window.
- **Restore the window (manual, outside the helper).** Tell the user to double-click the PhoneAudio tray icon (or use `显示主窗口` from its right-click menu). Then run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor`; expected `doctor OK` and the same PID. Record that this step was manual; the helper cannot click tray icons.
- **Exercise the tray menu (manual).** Right-click the tray icon and verify the menu labels `显示主窗口`, the current receiver toggle, and `退出`. Starting/stopping from the menu is an entry point of the receiver feature; mark it unverified unless the user actually did it. Do not use `Stop-Process` to test `退出`.
- **Record the startup entry.** Read and save the output of `(Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name PhoneAudio -ErrorAction SilentlyContinue).PhoneAudio`. Expected before the test: the quoted full PhoneAudio.exe path if the checkbox is On, or no output if Off.
- **Toggle `开机自启`.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 toggle -Id startWithWindowsCheck`. Expected stdout: `toggled id=startWithWindowsCheck name='开机自启' state=On->Off` or `Off->On`; `status` must print the new `startWithWindowsCheckToggle=` value, and the app log must contain a `ui-startup` event. Re-read the Run value: expected no value after Off and the quoted exe path after On. Restore the user's chosen state and record it.
- **Check actual sign-in (manual).** With the checkbox On, sign out and back in (or reboot); expected PhoneAudio.exe to start with the checkbox On and the receiver still requiring a manual Start. This cannot be driven by the helper; report it as unverified unless it was actually done.
- **Capture proof.** Save the pre-hide `status`/screenshot, the post-hide process check, the `ui-hide-to-tray` log line, and a post-restore `doctor` output under `.dsh\runs\verify-phoneaudio-<runId>\`. For startup include the toggle stdout, pre/post Run value, `ui-startup` log line, and evidence that the user's chosen state was restored.

## Gotchas

- After hiding, the helper's window-based actions (`doctor`, `status`, `snapshot`, `screenshot`, `click`, `toggle`, `start`, `stop`) report `CANNOT RUN`; this is the expected hidden state, not an app failure. Use the recorded PID and app log for the hidden period.
- The tray icon can be in the Windows 11 notification-area overflow; it may require a real click on the overflow chevron. Do not try to infer tray behavior from a process list alone. Tray-menu entries and restore are manual until a reliable harness path exists.
- The helper's `cleanup` works from the recorded PID even when the window is hidden; use it to end a failed run. Never end the user's instance.
- `退出` from the tray terminates the app directly, not through the helper; if the user does that, the state file becomes stale and `cleanup` will report the owned process is gone. Do not confuse a deliberate exit with a crash.
- The tray checkbox state and menu toggle text change with receiver state; read the latest state instead of hard-coding `PhoneAudio — 未启用`.
- `startWithWindowsCheck` is user-global, not scoped to the helper's data directory. Toggling it in any verification instance changes the real Run entry for the person's Windows account. Do not test it without consent and backup; leave the user's chosen state (currently On for this machine) restored. The checkbox and `ui-startup` log prove registration only; actual sign-in is a separate manual check.
- `toggle` only works on controls with a UIA TogglePattern (the checkboxes). ComboBox items still require real UI or a manual report.
- The helper's `launch` refuses while any PhoneAudio/Linked process exists, including a hidden verification instance; clean up before launching.
