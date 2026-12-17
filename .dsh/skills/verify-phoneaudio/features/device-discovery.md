# Bonded iPhone discovery and selection

PhoneAudio offers the iPhone that is already paired/bonded and exposes an A2DP Sink interface, selects it automatically when it is the only one, and shows it in the `iPhone` selector and the `绑定` status row. `刷新` rescans Bluetooth devices. Nearby devices that are not bonded are not accepted by design.

## Sub-features

- `device-list` shows the bonded iPhone in the selector and the `绑定` row.
- `device-refresh` rescans Bluetooth devices and updates the selector.
- `device-select` keeps the bonded iPhone selected so Start can be enabled.
- `device-scope` restricts the app to bonded iPhones rather than any nearby device.

## How to get to it (user POV)

- Launch PhoneAudio and read the `iPhone` selector above the status card and the `绑定` row in the status card.
- Choose `刷新` after pairing or connecting the iPhone.
- With more than one bonded iPhone, open the `iPhone` selector and choose the desired iPhone.
- Pairing/bonding is done in Windows Bluetooth settings outside the app; only the bonded iPhone appears in the app.

## Driving it with linked-ui.ps1

Preconditions:

- No `PhoneAudio` or legacy `Linked` process is running; the current build is present.
- One iPhone is already paired/bonded to Windows and its Bluetooth is on.
- The helper launched a fresh instance and `doctor` exits 0.
- The user has confirmed they want the app launched; the iPhone is not being driven by any script.

- **Launch and wait for discovery.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch`, then `pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor`. Expected: `launch OK`, a window title beginning `PhoneAudio`, and `doctor OK` with `fileVersion=0.1.0.0`. If discovery has not finished yet, repeat the status step below after a second.
- **Confirm the bonded iPhone is offered.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 status`. Expected: `deviceCombo=已绑定 iPhone`, `statusValue0=iPhone（已绑定 · 64:BD:6D:BD:AB:F6）` (the address comes from the test iPhone), and `startButtonEnabled=True`. The status label's value, not the selector's accessible name, identifies the selected device.
- **Refresh the device list.** Choose `刷新` by running `pwsh -NoProfile -File .\scripts\linked-ui.ps1 click -Id refreshButton`. Expected stdout: `clicked id=refreshButton name='刷新'`. Then inspect the newest `device-scan` app-log event:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
$log = Get-ChildItem (Join-Path $state.dataDir 'logs') -Filter 'linked-*.jsonl' | Sort-Object Name | Select-Object -Last 1
Select-String -Path $log.FullName -Pattern '"kind":"device-scan"' | Select-Object -Last 1
```

Expected: a `device-scan` event after the refresh with the bonded iPhone and `acceptedIphones` of at least 1; the selected device still appears in `statusValue0` after running `status` again.

- **Select among multiple bonded iPhones (manual).** When more than one bonded iPhone is present, open the `iPhone` selector in the app with the real mouse/keyboard and choose the desired one; the helper has no supported ComboBox-item command. Run `status` afterward and expect `statusValue0` to name the chosen iPhone. Record this as a manual step; do not claim it was automated.
- **Record proof.** Save `status` before and after, the `device-scan` log line, and a screenshot into `.dsh\runs\verify-phoneaudio-<runId>\` before cleanup.

## Gotchas

- `deviceCombo`'s accessible name is the fixed label `已绑定 iPhone`, even when a device is selected. Read `statusValue0` for the real selected-device value and `startButtonEnabled` for readiness.
- If no iPhone is bonded, the selector/status row is empty and Start stays disabled. Report the missing precondition; do not fake a device or insert one in settings.
- The UI lists no unbonded devices, but a one-phone UI run cannot positively prove that a nearby unbonded device was rejected. Say so if `device-scope` is claimed; do not substitute code inspection for the user-visible path.
- A phone shown as bonded may still be disconnected (Bluetooth off); discovery alone does not prove a connection can open. Continue with the receiver-state feature for that evidence.
- The helper refuses to launch while the user's own instance exists; never stop it by process name. A stale verification run is released only by `scripts\linked-ui.ps1 cleanup`.
- Legacy builds shared the same mutex and use a `Linked` window title; the helper accepts either title for Doctor, but this map targets the current `PhoneAudio` build.
