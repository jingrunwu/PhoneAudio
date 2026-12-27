using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Linked;

/// <summary>
/// Owns one A2DP capture -> resample -> default media render pipeline.
/// This is the workaround for the Windows A2DP sink silent-capture issue on this machine:
/// the phone audio is already available on the hidden capture endpoint, while the normal
/// Windows loopback/render path stays silent. If "Listen to this device" is enabled on
/// that capture endpoint, the Windows path is NOT silent and the song plays twice
/// (direct + bridge-delayed); NativeA2dpSessionGuard suppresses that second path.
/// </summary>
public sealed class BridgeSession : IDisposable
{
    private const float AudibleThreshold = 0.00001f; // -100 dBFS

    private readonly AppLog _log;
    private readonly MMDeviceEnumerator _enumerator;
    private readonly MMDevice _captureDevice;
    private readonly WasapiCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly WaveFormat _captureFormat;
    private readonly string _captureId;
    private readonly string _captureName;
    private readonly NativeA2dpSessionGuard _nativeGuard;

    private MMDevice _outputDevice;
    private WasapiOut _output;
    private WdlResamplingSampleProvider _resampler;
    private SampleToWaveProvider _waveProvider;
    private string _outputId;
    private volatile AudioEndpointInfo _outputInfo;

    private volatile bool _disposing;
    private volatile bool _captureEnded;
    private volatile string _captureEndReason;
    private volatile bool _outputFailed;
    private volatile string _outputFailureReason;
    private volatile bool _outputSwitching;
    private volatile bool _reattachOutput;
    private volatile RebufferGateSampleProvider _rebufferGate;
    private volatile DriftCorrectionSampleProvider _driftProvider;
    private int _prefillTargetMs;
    private volatile float _currentPeak;
    private float _bufferMs;
    private long _bytes;
    private long _callbacks;
    private long _dataCallbacks;
    private long _lastAudibleTicks;
    private long _lastPeakTicks;
    private int _disposeOnce;
    private long _lastOutputFailureLogTicks;
    private int _outputAttachFailures;
    private long _lastOutputInfoRefreshTicks;
    private long _lastDataCallbackTicks;
    private long _captureGapCount;
    private long _maxCaptureGapMs;
    private long _underrunEvents;
    private long _underrunSamples;
    private long _underrunEpisodes;
    private long _trimEvents;
    private long _lastStatsLogTicks;
    private const int MaxUnderrunLogs = 40;
    private const double StatsLogIntervalSeconds = 30.0;
    // Render buffer requested from WASAPI shared mode. 50 ms (down from
    // 100 ms) halves this stage's contribution to end-to-end latency while
    // still covering several 10 ms device periods of scheduling jitter.
    private const int OutputLatencyMs = 50;
    // Capture buffer requested from WASAPI shared mode. The NAudio default
    // (100 ms) delivers audio in ~100 ms bursts, so the jitter-buffer level
    // sawtooths by that much and any prefill target below it underruns at
    // every trough. 20 ms chunks keep the level near the target, which is
    // what makes the 40-60 ms low-latency targets viable. Chunking only;
    // the codec and sample path are unchanged.
    private const int CaptureLatencyMs = 20;
    private const double OutputInfoRefreshSeconds = 2.0;
    private const int BufferCapacityMs = 1200;

    public BridgeSession(string captureId, AppLog log, int prefillTargetMs)
    {
        _log = log;
        _captureId = captureId;
        _prefillTargetMs = AudioProfile.NormalizeBuffer(prefillTargetMs);
        _enumerator = new MMDeviceEnumerator();

        try
        {
            _captureDevice = _enumerator.GetDevice(captureId);
            if (_captureDevice == null)
                throw new InvalidOperationException("A2DP capture endpoint not found: " + captureId);
            _captureName = _captureDevice.FriendlyName;

            _capture = new WasapiCapture(_captureDevice, true, CaptureLatencyMs);
            _captureFormat = _capture.WaveFormat;
            _buffer = new BufferedWaveProvider(_captureFormat)
            {
                DiscardOnBufferOverflow = true,
                // ReadFully stays off: the rebuffer gate must see exactly how
                // many frames are available so it can rebuffer instead of
                // letting silence padding interleave with audio. The gate
                // itself always returns full reads to the render chain.
                ReadFully = false,
                BufferDuration = TimeSpan.FromMilliseconds(BufferCapacityMs)
            };

            // Start the renderer first, then start capture. Starting capture while the phone is
            // not streaming can block for ~30 seconds or fail; the supervisor retries that.
            var defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            AttachOutput(defaultDevice, initial: true);

            // Kill the second (Windows native / "Listen to this device")
            // rendering path before capture starts, or the same song plays
            // twice: once directly and once through this bridge.
            _nativeGuard = new NativeA2dpSessionGuard(_captureId, _log);
            _nativeGuard.EnsureSuppressed(force: true); 

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            var sw = Stopwatch.StartNew();
            _log.Info("capture-starting", "Opening A2DP capture endpoint", new
            {
                captureId,
                captureName = _captureName,
                captureFormat = _captureFormat.ToString(),
                captureState = _captureDevice.State.ToString(),
                prefillTargetMs = Volatile.Read(ref _prefillTargetMs)
            });
            _capture.StartRecording();
            _log.Info("capture-started", "A2DP capture is running", new
            {
                captureId,
                captureName = _captureName,
                captureFormat = _captureFormat.ToString(),
                elapsedMs = sw.ElapsedMilliseconds,
                output = _outputInfo?.Name,
                outputId = _outputInfo?.Id,
                prefillTargetMs = Volatile.Read(ref _prefillTargetMs)
            });
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string CaptureName => _captureName;
    public string CaptureId => _captureId;
    public AudioEndpointInfo OutputInfo => _outputInfo;
    public bool CaptureFailed => _captureEnded && !_disposing;
    public string CaptureFailureReason => _captureEndReason;
    public bool OutputFailed => _outputFailed;
    public string OutputFailureReason => _outputFailureReason;
    public bool HasOutput => _outputInfo != null;
    public string CaptureFormatText => _captureFormat?.ToString() ?? "";

    public long BytesReceived => Interlocked.Read(ref _bytes);
    public long DataCallbacks => Interlocked.Read(ref _dataCallbacks);
    public long CaptureGapCount => Interlocked.Read(ref _captureGapCount);
    public long MaxCaptureGapMs => Interlocked.Read(ref _maxCaptureGapMs);
    public long UnderrunEvents => Interlocked.Read(ref _underrunEvents);
    public long UnderrunSamples => Interlocked.Read(ref _underrunSamples);
    public long UnderrunEpisodes => Interlocked.Read(ref _underrunEpisodes);
    public long TrimEvents => Interlocked.Read(ref _trimEvents);
    public double DriftRatioPpm => ((_driftProvider?.CurrentRatio ?? 1.0) - 1.0) * 1_000_000.0;
    public float BufferMs => Volatile.Read(ref _bufferMs);
    public int PrefillTargetMs => Volatile.Read(ref _prefillTargetMs);
    public float CurrentPeak => DecayedPeak();

    /// <summary>
    /// Applies a new prefill target to this bridge. The gate reads its target on the audio
    /// thread; the supervisor reopens the output on its next tick so an already running
    /// stream also adopts the new target instead of keeping the old gate state forever.
    /// </summary>
    public void UpdatePrefillTarget(int targetMs)
    {
        if (_disposing) return;
        int normalized = AudioProfile.NormalizeBuffer(targetMs);
        int previous = Volatile.Read(ref _prefillTargetMs);
        if (previous == normalized) return;
        Volatile.Write(ref _prefillTargetMs, normalized);
        _rebufferGate?.SetTargetMs(normalized);
        _reattachOutput = true;
        _log.Info("bridge-buffer", "Output prebuffer target updated", new
        {
            previousMs = previous,
            targetMs = normalized,
            bufferedMs = Math.Round(BufferMs, 2)
        });
    }

    private float DecayedPeak()
    {
        long last = Volatile.Read(ref _lastPeakTicks);
        if (last == 0) return 0f;
        double age = (Stopwatch.GetTimestamp() - last) / (double)Stopwatch.Frequency;
        if (age > 0.6) return 0f;
        return _currentPeak;
    }

    public bool HasRecentAudible(TimeSpan window)
    {
        long last = Volatile.Read(ref _lastAudibleTicks);
        if (last == 0) return false;
        double age = (Stopwatch.GetTimestamp() - last) / (double)Stopwatch.Frequency;
        return age <= window.TotalSeconds;
    }

    public void EnsureOutputCurrent()
    {
        if (_disposing) return;
        MaybeLogStats();
        MMDevice current = null;
        try
        {
            current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            bool reattachForBuffer = _reattachOutput;
            bool sameOutput = _output != null &&
                              string.Equals(current.ID, _outputId, StringComparison.OrdinalIgnoreCase);
            bool needSwitch = _output == null || _outputFailed || !sameOutput || reattachForBuffer;
            if (needSwitch)
            {
                _reattachOutput = false;
                string reason = reattachForBuffer && sameOutput && !_outputFailed
                    ? "buffer-target"
                    : "default-changed";
                AttachOutput(current, initial: false, reason);
                current = null; // ownership transferred to _outputDevice
            }
            else
            {
                // Reading the endpoint's property store is expensive. Keep the output snapshot
                // reasonably fresh without hammering COM every 200 ms.
                long nowTicks = Stopwatch.GetTimestamp();
                long lastRefresh = Volatile.Read(ref _lastOutputInfoRefreshTicks);
                if (lastRefresh == 0 ||
                    (nowTicks - lastRefresh) / (double)Stopwatch.Frequency >= OutputInfoRefreshSeconds)
                {
                    try { _outputInfo = AudioEndpointInfo.Read(_outputDevice, "媒体默认（Multimedia）"); }
                    catch { }
                    Volatile.Write(ref _lastOutputInfoRefreshTicks, nowTicks);
                }
            }
        }
        catch (Exception ex)
        {
            if (!_outputFailed)
            {
                _outputFailed = true;
                _outputFailureReason = ex.Message;
                LogOutputFailure("No default media render endpoint is available", ex.Message);
            }
            _outputInfo = null;
        }
        finally
        {
            current?.Dispose();
        }
    }

    private void AttachOutput(MMDevice newDevice, bool initial, string reason = "default-changed")
    {
        _outputSwitching = true;
        bool logFailure = initial || ShouldLogOutputFailure();
        try
        {
            DetachOutput();
            _outputDevice = newDevice;
            _outputInfo = null;

            var mixFormat = newDevice.AudioClient.MixFormat;
            int targetMs = Volatile.Read(ref _prefillTargetMs);
            // Capture jitter buffer -> rebuffer gate -> drift correction ->
            // existing resample to the output mix rate. The gate re-accumulates
            // its cushion after underruns/pauses/track changes; the drift stage
            // keeps the buffer level centred on the target within ±0.1% so the
            // phone and sound-card clocks cannot walk it to overflow/underrun.
            var gated = new RebufferGateSampleProvider(
                _buffer.ToSampleProvider(),
                () => _buffer.BufferedDuration.TotalMilliseconds,
                () => _buffer.BufferedBytes / Math.Max(1, _captureFormat.BlockAlign),
                targetMs,
                OnGateReleased,
                OnGateUnderrun,
                OnGateTrim,
                () => _buffer.ClearBuffer());
            _rebufferGate = gated;
            var drift = new DriftCorrectionSampleProvider(
                gated,
                () => _buffer.BufferedDuration.TotalMilliseconds,
                () => Volatile.Read(ref _prefillTargetMs),
                () => gated.IsPlaying);
            _driftProvider = drift;
            _resampler = new WdlResamplingSampleProvider(drift, mixFormat.SampleRate);
            _waveProvider = new SampleToWaveProvider(_resampler);

            var output = new WasapiOut(newDevice, AudioClientShareMode.Shared, useEventSync: true, latency: OutputLatencyMs);
            output.PlaybackStopped += OnPlaybackStopped;
            output.Init(_waveProvider);
            output.Play();
            _output = output;
            _outputId = newDevice.ID;
            _outputFailed = false;
            _outputFailureReason = null;
            _outputAttachFailures = 0;
            _outputInfo = AudioEndpointInfo.Read(newDevice, "媒体默认（Multimedia）");
            Volatile.Write(ref _lastOutputInfoRefreshTicks, Stopwatch.GetTimestamp());

            if (!initial)
            {
                if (string.Equals(reason, "buffer-target", StringComparison.Ordinal))
                {
                    _log.Info("output-rebuffered", "Output endpoint reopened to apply the new prebuffer target", InfoData(_outputInfo));
                }
                else
                {
                    _log.Info("output-switched", "Default media render endpoint changed; audio bridge moved to the new endpoint", InfoData(_outputInfo));
                }
            }
        }
        catch (Exception ex)
        {
            _outputFailed = true;
            _outputFailureReason = ex.Message;
            _outputAttachFailures++;
            var failureInfo = _outputInfo;
            DetachOutput();
            _outputInfo = null;
            if (logFailure)
            {
                LogOutputFailure("Failed to open the default media render endpoint", ex.Message);
            }
            if (initial) throw;
        }
        finally
        {
            _outputSwitching = false;
        }
    }

    private bool ShouldLogOutputFailure()
    {
        long now = Stopwatch.GetTimestamp();
        long last = Interlocked.Read(ref _lastOutputFailureLogTicks);
        if (last != 0 && (now - last) / (double)Stopwatch.Frequency < 5.0) return false;
        Interlocked.Exchange(ref _lastOutputFailureLogTicks, now);
        return true;
    }

    private void LogOutputFailure(string message, string error)
    {
        _log.Error("output-unavailable", message, new { error, outputAttachFailures = _outputAttachFailures });
    }

    private void DetachOutput()
    {
        var output = _output;
        _output = null;
        if (output != null)
        {
            output.PlaybackStopped -= OnPlaybackStopped;
            try { output.Stop(); } catch { }
            try { output.Dispose(); } catch { }
        }
        var device = _outputDevice;
        _outputDevice = null;
        try { device?.Dispose(); } catch { }
        _outputId = null;
        _rebufferGate = null;
        _driftProvider = null;
    }

    private void OnPlaybackStopped(object sender, StoppedEventArgs e)
    {
        if (_disposing || _outputSwitching) return;
        _outputFailed = true;
        if (e.Exception != null) _outputFailureReason = e.Exception.Message;
        // The supervisor's EnsureOutputCurrent() notices the failure and reattaches.
    }

    private void OnRecordingStopped(object sender, StoppedEventArgs e)
    {
        if (_disposing) return;
        _captureEnded = true;
        _captureEndReason = e.Exception?.Message ?? "capture stream stopped";
    }

    private void OnGateReleased(RebufferGateSampleProvider.ReleaseInfo info)
    {
        _log.Info("bridge-prefill", "Output prebuffer reached; starting audio pass-through", new
        {
            targetMs = Volatile.Read(ref _prefillTargetMs),
            requiredMs = Math.Round(info.RequiredMs, 2),
            bufferedMs = Math.Round(info.BufferedMs, 2),
            holdMs = Math.Round(info.HoldMs, 2),
            reason = info.Reason,
            bufferCapacityMs = BufferCapacityMs,
            outputLatencyMs = OutputLatencyMs,
            underrunEvents = UnderrunEvents,
            underrunEpisodes = UnderrunEpisodes
        });
    }

    private void OnGateUnderrun(RebufferGateSampleProvider.UnderrunInfo info)
    {
        // One event per rebuffer episode: the gate holds silence until the
        // cushion is rebuilt instead of padding each short pull with silence,
        // so pause-time silence no longer inflates these counters.
        Interlocked.Increment(ref _underrunEvents);
        Interlocked.Add(ref _underrunSamples,
            Math.Max(0, info.RequestedFrames - info.AvailableFrames));
        long episodes = Interlocked.Increment(ref _underrunEpisodes);
        if (episodes > MaxUnderrunLogs) return;

        _log.Info("bridge-underrun", "Buffered input ran dry; rebuffering before resuming", new
        {
            requestedFrames = info.RequestedFrames,
            availableFrames = info.AvailableFrames,
            bufferedMs = Math.Round(info.BufferedMs, 2),
            requiredMs = Math.Round(info.RequiredMs, 2),
            consecutiveRebuffers = info.ConsecutiveRebuffers,
            underrunEvents = UnderrunEvents,
            underrunEpisodes = episodes
        });
    }

    private void OnGateTrim(RebufferGateSampleProvider.TrimInfo info)
    {
        long trims = Interlocked.Increment(ref _trimEvents);
        _log.Info("bridge-trim", "Capture backlog trimmed toward the buffer target", new
        {
            bufferedMs = Math.Round(info.BufferedMs, 2),
            discardedMs = Math.Round(info.DiscardedMs, 2),
            keepMs = Math.Round(info.KeepMs, 2),
            trimEvents = trims
        });
    }

    private void MaybeLogStats()
    {
        var gate = _rebufferGate;
        if (gate == null || !gate.IsPlaying) return;
        long now = Stopwatch.GetTimestamp();
        long last = Volatile.Read(ref _lastStatsLogTicks);
        if (last != 0 &&
            (now - last) / (double)Stopwatch.Frequency < StatsLogIntervalSeconds)
            return;
        Volatile.Write(ref _lastStatsLogTicks, now);
        _log.Info("bridge-stats", "Audio bridge buffer and drift state", new
        {
            bufferedMs = Math.Round(BufferMs, 2),
            smoothedBufferedMs = Math.Round(_driftProvider?.SmoothedBufferedMs ?? 0, 2),
            targetMs = Volatile.Read(ref _prefillTargetMs),
            driftRatioPpm = Math.Round(DriftRatioPpm, 1),
            outputLatencyMs = OutputLatencyMs,
            underrunEpisodes = UnderrunEpisodes,
            trimEvents = TrimEvents,
            dataCallbacks = DataCallbacks,
            captureLatencyMs = CaptureLatencyMs,
            captureGapCount = CaptureGapCount,
            maxCaptureGapMs = MaxCaptureGapMs,
            bytesReceived = BytesReceived
        });
    }

    private void OnDataAvailable(object sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        try { _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded); }
        catch { return; }

        Interlocked.Add(ref _bytes, e.BytesRecorded);
        Interlocked.Increment(ref _callbacks);
        Interlocked.Increment(ref _dataCallbacks);

        float peak = PeakOf(e.Buffer, e.BytesRecorded, _captureFormat);
        long now = Stopwatch.GetTimestamp();

        long previousDataTicks = Interlocked.Exchange(ref _lastDataCallbackTicks, now);
        if (previousDataTicks != 0)
        {
            double gapMs = (now - previousDataTicks) * 1000.0 / Stopwatch.Frequency;
            if (gapMs >= 250.0)
            {
                Interlocked.Increment(ref _captureGapCount);
                long rounded = (long)Math.Round(gapMs);
                long currentMax = Interlocked.Read(ref _maxCaptureGapMs);
                while (rounded > currentMax)
                {
                    long seen = Interlocked.CompareExchange(ref _maxCaptureGapMs, rounded, currentMax);
                    if (seen == currentMax) break;
                    currentMax = seen;
                }
                _log.Info("capture-gap", "A gap was observed before the next capture buffer arrived", new
                {
                    gapMs = rounded,
                    bufferedMs = (float)_buffer.BufferedDuration.TotalMilliseconds,
                    capture = _captureName
                });
            }
        }

        if (peak > AudibleThreshold)
        {
            _currentPeak = peak;
            Volatile.Write(ref _lastPeakTicks, now);
            Volatile.Write(ref _lastAudibleTicks, now);
        }
        try { Volatile.Write(ref _bufferMs, (float)_buffer.BufferedDuration.TotalMilliseconds); } catch { }
    }

    private static float PeakOf(byte[] buffer, int bytes, WaveFormat format)
    {
        float peak = 0f;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            for (int i = 0; i + 4 <= bytes; i += 4)
            {
                float value = BitConverter.ToSingle(buffer, i);
                float abs = Math.Abs(value);
                if (abs > peak) peak = abs;
            }
        }
        else if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16)
        {
            for (int i = 0; i + 2 <= bytes; i += 2)
            {
                float value = BitConverter.ToInt16(buffer, i) / 32768f;
                float abs = Math.Abs(value);
                if (abs > peak) peak = abs;
            }
        }
        return peak;
    }

    private static object InfoData(AudioEndpointInfo info) => info == null ? null : new
    {
        id = info.Id,
        name = info.Name,
        deviceName = info.DeviceName,
        formFactor = info.FormFactorLabel,
        isHeadphones = info.IsHeadphones,
        muted = info.Muted,
        volume = info.Volume,
        role = info.RoleLabel
    };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeOnce, 1) != 0) return;
        _disposing = true;

        try { if (_capture != null) _capture.DataAvailable -= OnDataAvailable; } catch { }
        try { if (_capture != null) _capture.RecordingStopped -= OnRecordingStopped; } catch { }
        try { _capture?.StopRecording(); } catch { }
        try { _capture?.Dispose(); } catch { }

        _outputSwitching = true;
        DetachOutput();
        _outputSwitching = false;
        _outputInfo = null;

        try { _nativeGuard?.Dispose(); } catch { }
        try { _captureDevice?.Dispose(); } catch { }
        try { _enumerator?.Dispose(); } catch { }
        _log?.Info("bridge-disposed", "Audio bridge disposed", new
        {
            captureId = _captureId,
            bytes = BytesReceived,
            dataCallbacks = DataCallbacks,
            captureGapCount = CaptureGapCount,
            maxCaptureGapMs = MaxCaptureGapMs,
            underrunEvents = UnderrunEvents,
            underrunSamples = UnderrunSamples,
            underrunEpisodes = UnderrunEpisodes,
            trimEvents = TrimEvents,
            driftRatioPpm = Math.Round(DriftRatioPpm, 1)
        });
    }
}
