# Acceptance tools (not part of the product)

These helpers exist only to give objective evidence for acceptance. They are not referenced by
`src/Linked` and are not shipped with the app.

## LoopRec

A WASAPI loopback recorder for the Windows default multimedia render endpoint. It proves what
the PC is actually playing (rather than trusting a connection state). Built with NAudio 2.2.1.

```powershell
dotnet build tools\LoopRec\LoopRec.csproj -c Release
dotnet tools\LoopRec\bin\Release\net7.0-windows10.0.19041.0\LoopRec.dll 60 runs\listen-1
```

It writes `loopback-default.wav` (PCM16, 48 kHz stereo on this PC) and `looprec-summary.json`.
It assumes the Windows mix format is 32-bit IEEE float and fails loudly if not; that is the
format on the development machine.

## analyze_loopback.py

```powershell
python tools\analyze_loopback.py runs\listen-1\loopback-default.wav
```

Prints one JSON object: duration, peak/RMS, clipping, stereo correlation, 100 ms digital-silence
gaps, audible span, longest quiet run, and a 2 s RMS timeline. Requires Python 3 + numpy.

## Acceptance script

Use `scripts\acceptance-audio.ps1` to run both tools against the currently running Linked app and
save the evidence under `runs\accept-<run-id>`. It samples the app's CPU/memory while recording and
extracts the app log window. The script does not start or restart the app; prepare the app and
iPhone playback first as described in the top-level README.
