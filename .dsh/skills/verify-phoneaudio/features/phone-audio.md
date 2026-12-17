# Hear iPhone media on the computer headphones

Play music or video on the iPhone, choose the Windows computer (My-PC) as the iPhone audio output, and PhoneAudio makes that A2DP media audio audible on the computer's default multimedia output. The app shows the actual output endpoint (`实际输出端点`) and the capture endpoint it is using, and provides a live level meter. The proof needs real iPhone playback, a recording of the Windows default output, and the user's confirmation that the headphones were audible.

## Sub-features

- `audio-setup` chooses the bonded iPhone as the phone output and the computer headphones as the Windows output.
- `audio-live` receives phone media audio and produces sound on the computer headphones.
- `audio-endpoints` shows the actual output endpoint and the A2DP capture endpoint, with a warning when the default output is not headphones or is muted.
- `audio-evidence` records the default output with WASAPI loopback and analyzes the resulting audio.

## How to get to it (user POV)

- On the iPhone, start playing media, open Control Center, tap the audio output control, and choose `My-PC` (the computer). Keep the phone playing.
- In Windows, set the multimedia default output to the headphones you want to hear; check their volume is not muted.
- In PhoneAudio, start the receiver (`启用并接收`), wait for `连接（OpenAsync）` to read `已打开（Opened）`, and read the `实际输出端点` and `采集端点` rows and the `手机音频信` meter.
- The sound comes out of the Windows default endpoint, not from a control inside PhoneAudio; PhoneAudio does not switch the Windows default.

## Driving it with acceptance-audio.ps1

Preconditions:

- The feature started with the helper; `doctor` exits 0; `start` completed and `statusValue2=已打开（Opened）`.
- The iPhone is bonded, Bluetooth-connected, and a person is available to play media and choose `My-PC` in Control Center.
- Windows' default multimedia output is the intended headphones, unmuted, and not at zero volume; `status`'s `outputValue` names them. Do not use a speaker or another render device for this proof.
- No other acceptance run currently owns `runs\accept-phoneaudio-audio-1` (choose a new run ID if it does).

- **Start the receiver and verify the endpoints.** Run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 start`, wait for `statusValue2=已打开（Opened）`, then run `pwsh -NoProfile -File .\scripts\linked-ui.ps1 status`. Expected once the phone is streaming: `statusValue5=麦克风 (iPhone A2DP SNK)`, `statusValue3=正在接收手机音频`, and `outputValue` naming the headphones (seeded machine: `耳机 (Realtek(R) Audio)（媒体默认（Multimedia）） · 耳机`). The exact endpoint name can differ; it must be the headphones the user wants.
- **Have the user play phone audio to the computer.** Tell the user, in one message: "Play a song or video on the iPhone and keep it playing; open Control Center, tap the audio output control, and choose My-PC. Then tell me when it's playing." Then re-run `status` until `statusValue3=正在接收手机音频`; if it remains `等待手机播放音频`, do not start recording yet.
- **Record 60 seconds of the computer output.** With the phone still playing and the user available:

```powershell
$state = Get-Content .\.dsh\runs\linked-ui-state.json -Raw | ConvertFrom-Json
pwsh -NoProfile -File .\scripts\acceptance-audio.ps1 -Seconds 60 -RunId phoneaudio-audio-1 -DataDir $state.dataDir
```

Expected: the script prints `验收录音完成：` and a `技术判定：PASS` block, and writes `runs\accept-phoneaudio-audio-1\result.json` plus the WAV, analysis JSON, LoopRec summary, `proc-sample.csv`, and filtered app log. It may display its three-step reminder and wait for streaming; that is the real-phone precondition, not a prompt you can skip with fake input. Do not pass `-NoPrompt` unless `statusValue3=正在接收手机音频` has already been observed.

- **Ask about what was heard.** Ask the user whether the computer headphones played the iPhone audio and whether any silent gaps came from pausing, changing tracks, or buffering. Record their answer. A technical PASS with no audible confirmation is not a completed hearing proof. If the technical verdict is FAIL, record the fail reasons and do not override them.
- **Record proof.** Keep `runs\accept-phoneaudio-audio-1\` intact and copy or reference its `result.json` and analyzer output from `.dsh\runs\verify-phoneaudio-<runId>\`. Do not commit raw WAVs.

## Gotchas

- A successful OpenAsync, an enabled receiver, or a non-zero level meter is not proof of audible headphone output. The required proof is the real iPhone playback, a completed acceptance recording of the default output, and the user's explicit confirmation.
- The app's actual output is whatever Windows' default multimedia endpoint is; PhoneAudio shows a warning when it is not headphones, but does not auto-switch. A recording from a speaker or a different endpoint does not prove headphone behavior.
- The acceptance script records the Windows default multimedia endpoint, not PhoneAudio's internal state. While it runs, do not change the Windows default output, mute the device, or change the phone's media output.
- Acceptance silence segments are not automatically bridge faults. This map's prior 60-second run and 300-second run had digital-silence stretches the user identified as track changes/pauses. Ask the user before labeling a gap a dropout.
- A 60-second acceptance is not the required 30–60 minute endurance proof. The latter needs a separate uninterrupted run and should be labeled as pending unless completed.
- Loopback captures may contain private audio. They stay under the gitignored `runs\` directories; do not commit WAVs.
- The helper's `status` uses `outputValue` for the output row; if the user changes the Windows output during the run, the app may re-attach and the evidence must name the endpoint that was actually recorded.
- The iPhone may lock; for this 60-second run the user should keep it playing and not switch the output away. If the phone cannot be used, report the unmet precondition instead of synthesizing audio.
