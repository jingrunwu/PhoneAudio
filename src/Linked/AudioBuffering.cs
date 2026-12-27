using System.Diagnostics;
using NAudio.Wave;

namespace Linked;

/// <summary>
/// Rebuffering gate between the capture jitter buffer and the render chain.
///
/// The old prefill gate opened exactly once. After a pause, a track change or a
/// Bluetooth jitter burst drained the buffer, playback resumed with almost no
/// cushion and every following packet gap became an audible silence-padded
/// underrun. This gate re-enters the holding state whenever a render pull
/// cannot be satisfied in full, then stays silent until a cushion has built up
/// again:
///
///   * first underrun after stable playback: rebuffer to half the target, so
///     the added silence gap stays short while still restoring a cushion;
///   * a repeat underrun soon after release: rebuffer to the full target;
///   * a long hold (pause / track change): the requirement rises to the full
///     target and any stale residue is cleared, so resume starts clean with
///     the full cushion instead of a fragment of the previous track.
///
/// Release and underrun tails are faded over 5 ms so the silence transitions
/// do not click. While playing normally samples pass through unchanged.
///
/// A pathological backlog (capture delivering queued audio faster than real
/// time) is trimmed back toward the target instead of growing to the jitter
/// buffer capacity, where overflow would discard samples abruptly.
/// </summary>
internal sealed class RebufferGateSampleProvider : ISampleProvider
{
    public readonly record struct ReleaseInfo(
        double BufferedMs, double RequiredMs, double HoldMs, string Reason);

    public readonly record struct UnderrunInfo(
        int RequestedFrames, int AvailableFrames, double BufferedMs,
        double RequiredMs, int ConsecutiveRebuffers);

    public readonly record struct TrimInfo(
        double BufferedMs, double DiscardedMs, double KeepMs);

    private const double LongHoldSeconds = 0.8;
    private const double StableResetSeconds = 10.0;
    private const double FirstRebufferFraction = 0.5;
    private const double MinRebufferMs = 30.0;
    private const double TrimThresholdMinMs = 600.0;
    private const double TrimExcessMs = 400.0;
    private const double TrimKeepExtraMs = 60.0;
    private const int FadeMs = 5;

    private readonly ISampleProvider _source;
    private readonly Func<double> _bufferedMs;
    private readonly Func<int> _availableFrames;
    private readonly Action _clearStale;
    private readonly Func<double> _nowSeconds;
    private readonly Action<ReleaseInfo> _onReleased;
    private readonly Action<UnderrunInfo> _onUnderrun;
    private readonly Action<TrimInfo> _onTrim;
    private readonly int _channels;
    private readonly int _fadeFrames;

    private double _targetMs;
    private double _appliedTargetMs;
    private double _requiredMs;
    private volatile int _playing;
    private double _holdStartedAt;
    private double _lastReleaseAt = double.NegativeInfinity;
    private int _consecutiveRebuffers;
    private bool _staleCleared;
    private int _fadeInRemaining;
    private string _holdReason = "initial";
    private float[] _scratch = Array.Empty<float>();

    public RebufferGateSampleProvider(
        ISampleProvider source,
        Func<double> bufferedMs,
        Func<int> availableFrames,
        double targetMs,
        Action<ReleaseInfo> onReleased = null,
        Action<UnderrunInfo> onUnderrun = null,
        Action<TrimInfo> onTrim = null,
        Action clearStale = null,
        Func<double> nowSeconds = null)
    {
        _source = source;
        _bufferedMs = bufferedMs;
        _availableFrames = availableFrames;
        _clearStale = clearStale;
        _nowSeconds = nowSeconds ?? DefaultNowSeconds;
        _onReleased = onReleased;
        _onUnderrun = onUnderrun;
        _onTrim = onTrim;
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);
        _fadeFrames = Math.Max(1, WaveFormat.SampleRate * FadeMs / 1000);
        _targetMs = targetMs;
        _appliedTargetMs = targetMs;
        _requiredMs = targetMs;
        _holdStartedAt = _nowSeconds();
    }

    public WaveFormat WaveFormat { get; }

    public bool IsPlaying => _playing != 0;

    public double TargetMs => Volatile.Read(ref _targetMs);

    /// <summary>Called from the supervisor thread; applied on the audio thread.</summary>
    public void SetTargetMs(double targetMs)
    {
        Volatile.Write(ref _targetMs, targetMs);
    }

    private static double DefaultNowSeconds() =>
        Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / _channels;
        if (frames <= 0) return count;

        ApplyTargetChange();
        TrimIfBacklogged();

        if (!IsPlaying)
        {
            double now = _nowSeconds();
            double holdMs = (now - _holdStartedAt) * 1000.0;
            if (holdMs >= LongHoldSeconds * 1000.0 && !_staleCleared)
            {
                // Pause / track change: demand the full cushion on resume and
                // drop any stale residue so it cannot blip before new audio.
                _requiredMs = _appliedTargetMs;
                _staleCleared = true;
                if (_holdReason == "underrun") _holdReason = "resume";
                if (_bufferedMs() < _requiredMs) _clearStale?.Invoke();
            }

            double bufferedMs = _bufferedMs();
            if (bufferedMs < _requiredMs)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            _playing = 1;
            _lastReleaseAt = now;
            _fadeInRemaining = _fadeFrames;
            _onReleased?.Invoke(new ReleaseInfo(bufferedMs, _requiredMs, holdMs, _holdReason));
        }

        int available = Math.Max(0, _availableFrames());
        if (available < frames)
        {
            int readSamples = available > 0
                ? _source.Read(buffer, offset, available * _channels)
                : 0;
            ApplyFadeOut(buffer, offset, readSamples / _channels);
            if (readSamples < count)
                Array.Clear(buffer, offset + readSamples, count - readSamples);
            EnterHoldAfterUnderrun(frames, available);
            return count;
        }

        int read = _source.Read(buffer, offset, count);
        if (read < count)
        {
            // The buffer shrank between the availability check and the read
            // (concurrent clear). Treat it as an underrun rather than letting
            // the downstream resampler see a short read.
            ApplyFadeOut(buffer, offset, read / _channels);
            Array.Clear(buffer, offset + read, count - read);
            EnterHoldAfterUnderrun(frames, read / _channels);
            return count;
        }

        ApplyFadeIn(buffer, offset, frames);
        return count;
    }

    private void EnterHoldAfterUnderrun(int requestedFrames, int availableFrames)
    {
        double now = _nowSeconds();
        if (now - _lastReleaseAt >= StableResetSeconds)
            _consecutiveRebuffers = 0;
        _consecutiveRebuffers++;

        _requiredMs = _consecutiveRebuffers <= 1
            ? Math.Max(MinRebufferMs, _appliedTargetMs * FirstRebufferFraction)
            : _appliedTargetMs;
        _requiredMs = Math.Min(_requiredMs, _appliedTargetMs);

        _playing = 0;
        _holdStartedAt = now;
        _holdReason = "underrun";
        _staleCleared = false;
        _fadeInRemaining = 0;
        // Report the level at the moment of shortage (the available tail),
        // not the post-consume level, which is always near zero here.
        double bufferedMs = availableFrames * 1000.0 / WaveFormat.SampleRate;
        _onUnderrun?.Invoke(new UnderrunInfo(
            requestedFrames, availableFrames, bufferedMs,
            _requiredMs, _consecutiveRebuffers));
    }

    private void ApplyTargetChange()
    {
        double target = Volatile.Read(ref _targetMs);
        if (Math.Abs(target - _appliedTargetMs) < 0.001) return;
        if (!IsPlaying && _appliedTargetMs > 0)
        {
            _requiredMs = Math.Clamp(
                _requiredMs * target / _appliedTargetMs,
                Math.Min(MinRebufferMs, target), target);
        }
        _appliedTargetMs = target;
    }

    private void TrimIfBacklogged()
    {
        double bufferedMs = _bufferedMs();
        double threshold = Math.Max(TrimThresholdMinMs, _appliedTargetMs + TrimExcessMs);
        if (bufferedMs <= threshold) return;

        double keepMs = _appliedTargetMs + TrimKeepExtraMs;
        int discardFrames = (int)((bufferedMs - keepMs) * WaveFormat.SampleRate / 1000.0);
        discardFrames = Math.Min(discardFrames, Math.Max(0, _availableFrames()));
        if (discardFrames <= 0) return;

        if (_scratch.Length < 8192) _scratch = new float[8192];
        int remaining = discardFrames;
        while (remaining > 0)
        {
            int chunkFrames = Math.Min(remaining, _scratch.Length / _channels);
            int read = _source.Read(_scratch, 0, chunkFrames * _channels);
            if (read <= 0) break;
            remaining -= read / _channels;
        }

        double discardedMs = (discardFrames - remaining) * 1000.0 / WaveFormat.SampleRate;
        if (discardedMs <= 0) return;
        _fadeInRemaining = _fadeFrames;
        _onTrim?.Invoke(new TrimInfo(bufferedMs, discardedMs, keepMs));
    }

    private void ApplyFadeIn(float[] buffer, int offset, int frames)
    {
        if (_fadeInRemaining <= 0) return;
        int fade = Math.Min(frames, _fadeInRemaining);
        for (int f = 0; f < fade; f++)
        {
            int done = _fadeFrames - _fadeInRemaining + f;
            double gain = 0.5 - 0.5 * Math.Cos(Math.PI * (done + 1) / _fadeFrames);
            int index = offset + f * _channels;
            for (int ch = 0; ch < _channels; ch++)
                buffer[index + ch] = (float)(buffer[index + ch] * gain);
        }
        _fadeInRemaining -= fade;
    }

    private void ApplyFadeOut(float[] buffer, int offset, int validFrames)
    {
        if (validFrames <= 0) return;
        int fade = Math.Min(validFrames, _fadeFrames);
        int start = validFrames - fade;
        for (int f = 0; f < fade; f++)
        {
            double gain = 0.5 + 0.5 * Math.Cos(Math.PI * (f + 1) / fade);
            int index = offset + (start + f) * _channels;
            for (int ch = 0; ch < _channels; ch++)
                buffer[index + ch] = (float)(buffer[index + ch] * gain);
        }
    }
}

/// <summary>
/// Buffer-level feedback controller for clock-drift correction.
///
/// The phone's Bluetooth clock and the sound card clock differ by tens of
/// parts per million, so without correction the jitter buffer level walks
/// monotonically toward overflow (discarded samples) or underrun. This
/// controller turns the smoothed buffer error into a consumption-rate ratio
/// capped at ±0.1% (1000 ppm, far above crystal drift, inaudible as pitch).
/// A deadband around the target keeps packet-size quantization from making
/// the ratio hunt; inside the deadband playback is bit-exact.
/// </summary>
internal sealed class DriftController
{
    public const double MaxCorrection = 0.001;
    public const double DeadbandMs = 8.0;
    public const double GainPerMs = 0.00001;
    public const double SlewPerSecond = 0.0002;
    public const double EmaTauSeconds = 3.0;

    private double _emaMs;
    private bool _emaInitialized;
    private double _ratio = 1.0;

    public double Ratio => Volatile.Read(ref _ratio);
    public double SmoothedBufferedMs => Volatile.Read(ref _emaMs);

    /// <summary>Test hook: preset the ratio without slewing.</summary>
    internal void SetRatio(double ratio)
    {
        Volatile.Write(ref _ratio, Math.Clamp(ratio, 1.0 - MaxCorrection, 1.0 + MaxCorrection));
    }

    public double Update(double bufferedMs, double targetMs, double dtSeconds, bool playing)
    {
        double dt = Math.Clamp(dtSeconds, 0.001, 0.5);
        if (!playing)
        {
            // Re-seed the level estimate on the next release so the build-up
            // during holding is not mistaken for a backlog.
            _emaInitialized = false;
            MoveRatioToward(1.0, dt);
            return Ratio;
        }

        if (!_emaInitialized)
        {
            Volatile.Write(ref _emaMs, bufferedMs);
            _emaInitialized = true;
        }
        else
        {
            double alpha = 1.0 - Math.Exp(-dt / EmaTauSeconds);
            Volatile.Write(ref _emaMs, _emaMs + (bufferedMs - _emaMs) * alpha);
        }

        double error = _emaMs - targetMs;
        double excess = Math.Abs(error) <= DeadbandMs
            ? 0.0
            : error - Math.Sign(error) * DeadbandMs;
        double desired = 1.0 + Math.Clamp(
            excess * GainPerMs, -MaxCorrection, MaxCorrection);
        MoveRatioToward(desired, dt);
        return Ratio;
    }

    private void MoveRatioToward(double desired, double dtSeconds)
    {
        double maxDelta = SlewPerSecond * dtSeconds;
        double delta = Math.Clamp(desired - _ratio, -maxDelta, maxDelta);
        Volatile.Write(ref _ratio, _ratio + delta);
    }
}

/// <summary>
/// Applies the drift controller's ratio as a fractional consumption rate:
/// ratio &gt; 1 consumes input slightly faster than real time (buffer above
/// target), ratio &lt; 1 slightly slower (buffer below target).
///
/// Interpolation is a 32-tap Hann-windowed sinc, transparent at these ratios
/// and higher quality than the linear interpolation the existing downstream
/// resampler would apply to a rate tweak, so the audible path is not degraded.
/// At ratio exactly 1 with integer phase, samples pass through bit-exact.
/// The codec, capture format and downstream resample to the output mix rate
/// are untouched.
/// </summary>
internal sealed class DriftCorrectionSampleProvider : ISampleProvider
{
    private const int Taps = 32;
    private const int HalfTaps = Taps / 2;

    private readonly ISampleProvider _source;
    private readonly Func<double> _bufferedMs;
    private readonly Func<double> _targetMs;
    private readonly Func<bool> _isPlaying;
    private readonly DriftController _controller;
    private readonly int _channels;
    private readonly double[] _weights = new double[Taps];

    private float[] _queue = new float[16384];
    private int _queueFrames;
    private double _phase;

    public DriftCorrectionSampleProvider(
        ISampleProvider source,
        Func<double> bufferedMs,
        Func<double> targetMs,
        Func<bool> isPlaying,
        DriftController controller = null)
    {
        _source = source;
        _bufferedMs = bufferedMs;
        _targetMs = targetMs;
        _isPlaying = isPlaying;
        _controller = controller ?? new DriftController();
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);
    }

    public WaveFormat WaveFormat { get; }

    public double CurrentRatio => _controller.Ratio;
    public double SmoothedBufferedMs => _controller.SmoothedBufferedMs;

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / _channels;
        if (frames <= 0) return count;

        double dt = frames / (double)WaveFormat.SampleRate;
        double ratio = _controller.Update(_bufferedMs(), _targetMs(), dt, _isPlaying());

        double lastPosition = _phase + (frames - 1) * ratio;
        int needFrames = (int)Math.Ceiling(lastPosition) + HalfTaps + 1;
        PullUntil(needFrames);

        bool exactPhase = Math.Abs(_phase - Math.Round(_phase)) < 1e-9;
        if (ratio == 1.0 && exactPhase)
        {
            int startFrame = (int)Math.Round(_phase);
            for (int f = 0; f < frames; f++)
                CopyFrame(startFrame + f, buffer, offset + f * _channels);
        }
        else
        {
            for (int f = 0; f < frames; f++)
                InterpolateFrame(_phase + f * ratio, buffer, offset + f * _channels);
        }

        _phase += frames * ratio;
        int drop = (int)Math.Floor(_phase) - HalfTaps;
        if (drop > 0)
        {
            drop = Math.Min(drop, _queueFrames);
            int remainingFrames = _queueFrames - drop;
            if (remainingFrames > 0)
            {
                Array.Copy(_queue, drop * _channels, _queue, 0,
                    remainingFrames * _channels);
            }
            _queueFrames = remainingFrames;
            _phase -= drop;
        }

        return count;
    }

    private void PullUntil(int needFrames)
    {
        if (needFrames <= _queueFrames) return;
        EnsureCapacity(needFrames);
        int wantFrames = needFrames - _queueFrames;
        int read = _source.Read(_queue, _queueFrames * _channels, wantFrames * _channels);
        int readFrames = read / _channels;
        if (readFrames < wantFrames)
        {
            // Upstream (the rebuffer gate) always pads to a full read, so this
            // is only a safety net: conceal with silence, never short-read.
            Array.Clear(_queue, (_queueFrames + readFrames) * _channels,
                (wantFrames - readFrames) * _channels);
        }
        _queueFrames = needFrames;
    }

    private void EnsureCapacity(int frames)
    {
        int needed = frames * _channels;
        if (_queue.Length >= needed) return;
        int capacity = _queue.Length;
        while (capacity < needed) capacity *= 2;
        Array.Resize(ref _queue, capacity);
    }

    private void CopyFrame(int frame, float[] buffer, int offset)
    {
        if (frame < 0 || frame >= _queueFrames)
        {
            Array.Clear(buffer, offset, _channels);
            return;
        }
        Array.Copy(_queue, frame * _channels, buffer, offset, _channels);
    }

    private void InterpolateFrame(double position, float[] buffer, int offset)
    {
        long center = (long)Math.Floor(position);
        double fraction = position - center;
        if (fraction < 1e-9)
        {
            CopyFrame((int)center, buffer, offset);
            return;
        }

        double weightSum = 0;
        for (int tap = 0; tap < Taps; tap++)
        {
            // Sample index center-HalfTaps+1+tap, distance from position.
            double distance = fraction + HalfTaps - 1 - tap;
            double weight = Sinc(distance) *
                (0.5 + 0.5 * Math.Cos(Math.PI * distance / HalfTaps));
            _weights[tap] = weight;
            weightSum += weight;
        }

        for (int ch = 0; ch < _channels; ch++)
        {
            double sum = 0;
            for (int tap = 0; tap < Taps; tap++)
            {
                long frame = center - HalfTaps + 1 + tap;
                if (frame < 0 || frame >= _queueFrames) continue;
                sum += _weights[tap] * _queue[frame * _channels + ch];
            }
            buffer[offset + ch] = (float)(sum / weightSum);
        }
    }

    private static double Sinc(double x)
    {
        if (Math.Abs(x) < 1e-9) return 1.0;
        double piX = Math.PI * x;
        return Math.Sin(piX) / piX;
    }
}
