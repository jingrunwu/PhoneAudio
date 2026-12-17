using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Linked;

/// <summary>
/// Owns one A2DP capture -> resample -> default media render pipeline.
/// This is the workaround for the Windows A2DP sink silent-capture issue on this machine:
/// the phone audio is already available on the hidden capture endpoint, while the normal
/// Windows loopback/render path stays silent.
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
    private const double OutputInfoRefreshSeconds = 2.0;

    public BridgeSession(string captureId, AppLog log)
    {
        _log = log;
        _captureId = captureId;
        _enumerator = new MMDeviceEnumerator();

        try
        {
            _captureDevice = _enumerator.GetDevice(captureId);
            if (_captureDevice == null)
                throw new InvalidOperationException("A2DP capture endpoint not found: " + captureId);
            _captureName = _captureDevice.FriendlyName;

            _capture = new WasapiCapture(_captureDevice);
            _captureFormat = _capture.WaveFormat;
            _buffer = new BufferedWaveProvider(_captureFormat)
            {
                DiscardOnBufferOverflow = true,
                ReadFully = true,
                BufferDuration = TimeSpan.FromMilliseconds(400)
            };

            // Start the renderer first, then start capture. Starting capture while the phone is
            // not streaming can block for ~30 seconds or fail; the supervisor retries that.
            var defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            AttachOutput(defaultDevice, initial: true);

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            var sw = Stopwatch.StartNew();
            _log.Info("capture-starting", "Opening A2DP capture endpoint", new
            {
                captureId,
                captureName = _captureName,
                captureFormat = _captureFormat.ToString(),
                captureState = _captureDevice.State.ToString()
            });
            _capture.StartRecording();
            _log.Info("capture-started", "A2DP capture is running", new
            {
                captureId,
                captureName = _captureName,
                captureFormat = _captureFormat.ToString(),
                elapsedMs = sw.ElapsedMilliseconds,
                output = _outputInfo?.Name,
                outputId = _outputInfo?.Id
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
    public float BufferMs => Volatile.Read(ref _bufferMs);
    public float CurrentPeak => DecayedPeak();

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
        MMDevice current = null;
        try
        {
            current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            bool needSwitch = _output == null || _outputFailed ||
                              !string.Equals(current.ID, _outputId, StringComparison.OrdinalIgnoreCase);
            if (needSwitch)
            {
                AttachOutput(current, initial: false);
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

    private void AttachOutput(MMDevice newDevice, bool initial)
    {
        _outputSwitching = true;
        bool logFailure = initial || ShouldLogOutputFailure();
        try
        {
            DetachOutput();
            _outputDevice = newDevice;
            _outputInfo = null;

            var mixFormat = newDevice.AudioClient.MixFormat;
            _resampler = new WdlResamplingSampleProvider(_buffer.ToSampleProvider(), mixFormat.SampleRate);
            _waveProvider = new SampleToWaveProvider(_resampler);

            var output = new WasapiOut(newDevice, AudioClientShareMode.Shared, useEventSync: true, latency: 100);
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
                _log.Info("output-switched", "Default media render endpoint changed; audio bridge moved to the new endpoint", InfoData(_outputInfo));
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

        try { _captureDevice?.Dispose(); } catch { }
        try { _enumerator?.Dispose(); } catch { }
        _log?.Info("bridge-disposed", "Audio bridge disposed", new
        {
            captureId = _captureId,
            bytes = BytesReceived,
            dataCallbacks = DataCallbacks,
            captureGapCount = CaptureGapCount,
            maxCaptureGapMs = MaxCaptureGapMs
        });
    }
}
