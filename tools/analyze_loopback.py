"""Analyze a LoopRec 16-bit PCM loopback recording.

Usage: python tools/analyze_loopback.py <loopback-default.wav>
Prints one JSON object with duration, level, stereo, and silence-gap observations.
Requires Python 3 + numpy. Acceptance helper only, not part of the Linked product.
"""
import json
import math
import sys
import wave

import numpy as np

path = sys.argv[1]
with wave.open(path, "rb") as w:
    nch, sw, sr, nframes = w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()
    raw = w.readframes(nframes)

if sw != 2:
    raise SystemExit(f"expected 16-bit PCM, got {sw * 8}-bit")
x = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
if nch > 1:
    x = x.reshape(-1, nch)
    mono = x.mean(axis=1)
else:
    mono = x

duration = len(mono) / sr
peak = float(np.max(np.abs(x))) if len(x) else 0.0
rms = float(np.sqrt(np.mean(mono.astype(np.float64) ** 2))) if len(mono) else 0.0
rms_db = 20 * math.log10(max(rms, 1e-12))
clipped = int(np.count_nonzero(np.abs(x) >= 0.999))


def frames_db(frame_seconds, threshold_db=-70.0, min_gap_seconds=0.08):
    win = int(round(sr * frame_seconds))
    n = len(mono) // win
    if n == 0:
        return [], -240.0, -240.0, -240.0
    frames = mono[: n * win].reshape(n, win)
    dbs = 20 * np.log10(np.sqrt(np.mean(frames.astype(np.float64) ** 2, axis=1)) + 1e-12)
    silent = dbs < threshold_db
    out = []
    start = None
    for i, s in enumerate(silent):
        if s and start is None:
            start = i
        if (not s or i == n - 1) and start is not None:
            end = i if not s else i + 1
            dur = (end - start) * frame_seconds
            if dur >= min_gap_seconds:
                out.append((start * frame_seconds, end * frame_seconds, dur, float(np.min(dbs[start:end]))))
            start = None
    return out, float(np.min(dbs)), float(np.median(dbs)), float(np.max(dbs))


result = {
    "file": path,
    "channels": nch,
    "sampleWidthBytes": sw,
    "sampleRate": sr,
    "frames": nframes,
    "durationSec": round(duration, 3),
    "peak": peak,
    "peakDb": round(20 * math.log10(max(peak, 1e-12)), 2),
    "rmsDb": round(rms_db, 2),
    "clippedSamples": clipped,
    "dc": float(np.mean(mono)) if len(mono) else 0.0,
}
if nch == 2:
    left, right = x[:, 0], x[:, 1]
    lr = float(np.corrcoef(left, right)[0, 1]) if np.std(left) > 0 and np.std(right) > 0 else 0.0
    result["lrCorrelation"] = round(lr, 4)
    result["leftRmsDb"] = round(float(20 * math.log10(max(np.sqrt(np.mean(left.astype(np.float64) ** 2)), 1e-12))), 2)
    result["rightRmsDb"] = round(float(20 * math.log10(max(np.sqrt(np.mean(right.astype(np.float64) ** 2)), 1e-12))), 2)

# Near-digital-silence gaps (100 ms frames, threshold -70 dBFS).
silent100 = frames_db(0.100, -70.0, 0.100)
result["silentGaps100msAfter"] = [
    {"start": round(s[0], 2), "end": round(s[1], 2), "dur": round(s[2], 2), "minDb": round(s[3], 1)}
    for s in silent100[0]
]
result["frameDb100msMinMedianMax"] = [round(silent100[1], 2), round(silent100[2], 2), round(silent100[3], 2)]

# 50 ms frames above -60 dBFS; report the audible span and longest near-silence.
win = int(round(sr * 0.05))
n = len(mono) // win
if n:
    frames = mono[: n * win].reshape(n, win)
    dbs = 20 * np.log10(np.sqrt(np.mean(frames.astype(np.float64) ** 2, axis=1)) + 1e-12)
    audible = np.where(dbs > -60.0)[0]
    result["audibleFrameCount50ms"] = int(len(audible))
    result["audibleSpanSec"] = [round(audible[0] * 0.05, 2), round((audible[-1] + 1) * 0.05, 2)] if len(audible) else None
    result["quietFramesBelowMinus60Db"] = int(np.count_nonzero(dbs <= -60.0))
    longest = 0
    result["longestQuietRun50msSec"] = 0.0
    for s in dbs <= -60.0:
        if s:
            longest += 1
            result["longestQuietRun50msSec"] = max(result["longestQuietRun50msSec"], longest * 0.05)
        else:
            longest = 0
else:
    result["audibleFrameCount50ms"] = 0
    result["audibleSpanSec"] = None
    result["quietFramesBelowMinus60Db"] = 0
    result["longestQuietRun50msSec"] = 0.0

# 2 s RMS timeline (dBFS), useful to see continuity.
step = sr * 2
timeline = []
for start in range(0, len(mono), step):
    chunk = mono[start:start + step]
    if len(chunk) < sr // 4:
        continue
    r = float(np.sqrt(np.mean(chunk.astype(np.float64) ** 2)))
    timeline.append(round(float(20 * math.log10(max(r, 1e-12))), 1))
result["rmsDbPer2s"] = timeline

print(json.dumps(result, ensure_ascii=False, indent=2))
