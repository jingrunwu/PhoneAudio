using System.Diagnostics;
using Windows.Media.Audio;

namespace Linked;

public sealed record EngineSnapshot(
    bool Enabled,
    bool StopRequested,
    bool SinkEnabled,
    bool Opened,
    bool OpenAttempting,
    bool CaptureActive,
    bool CaptureAttempting,
    bool Streaming,
    string DeviceName,
    string DeviceId,
    bool AutoReconnect,
    ReceiverFailure Failure,
    AudioEndpointInfo Output,
    bool OutputIsBridge,
    string CaptureName,
    float Level,
    float BufferMs,
    long Bytes,
    int ReconnectAttempts);

/// <summary>
/// Connection and audio lifecycle for one bonded iPhone.
/// State is deliberately layered: pairing (checked by DeviceCatalog) != sink enabled
/// (AudioPlaybackConnection.StartAsync) != connection opened (OpenAsync/State==Opened)
/// != streaming (real audio observed on the hidden A2DP capture endpoint).
/// </summary>
public sealed class ReceiverEngine : IDisposable
{
    private enum OpenOutcome { Success, Failed, TimedOut }

    private readonly object _gate = new();
    private readonly AppLog _log;
    private readonly CancellationTokenSource _lifeCts = new();
    private readonly Task _monitorTask;

    private CancellationTokenSource _runCts;
    private Task _runTask;
    private CancellationTokenSource _supervisorCts;
    private Task _supervisorTask;
    private PhoneDevice _device;
    private BridgeSession _bridge;
    private AudioEndpointInfo _defaultOutput;
    private volatile bool _autoReconnect;
    private volatile int _bufferTargetMs;

    private bool _enabled;
    private bool _stopRequested;
    private bool _sinkEnabled;
    private bool _opened;
    private bool _openAttempting;
    private bool _captureActive;
    private bool _captureAttempting;
    private bool _streaming;
    private ReceiverFailure _failure;
    private string _captureName;
    private DateTimeOffset? _openedAt;
    private int _reconnectAttempts;

    public ReceiverEngine(AppLog log, bool autoReconnect, int bufferTargetMs)
    {
        _log = log;
        _autoReconnect = autoReconnect;
        _bufferTargetMs = AudioProfile.NormalizeBuffer(bufferTargetMs);
        _monitorTask = Task.Run(() => MonitorOutputsAsync(_lifeCts.Token));
    }

    public void UpdateAutoReconnect(bool value) => _autoReconnect = value;

    public void UpdateBufferTarget(int bufferTargetMs)
    {
        int normalized = AudioProfile.NormalizeBuffer(bufferTargetMs);
        BridgeSession bridge;
        lock (_gate)
        {
            _bufferTargetMs = normalized;
            bridge = _bridge;
        }
        bridge?.UpdatePrefillTarget(normalized);
        _log.Info("engine-buffer", "Receiver prefill target updated", new { targetMs = normalized, bridgeRunning = bridge != null });
    }

    public void Enable(PhoneDevice device)
    {
        CancellationTokenSource runCts;
        lock (_gate)
        {
            if (_runTask != null) return;
            _device = device;
            _enabled = true;
            _stopRequested = false;
            _sinkEnabled = false;
            _opened = false;
            _openAttempting = false;
            _captureActive = false;
            _captureAttempting = false;
            _streaming = false;
            _failure = null;
            _captureName = null;
            _openedAt = null;
            _reconnectAttempts = 0;
            _bridge = null;
            runCts = new CancellationTokenSource();
            _runCts = runCts;
            _log.Info("engine-start", "Starting A2DP receiver", new
            {
                device = device.Name,
                address = device.Address,
                a2dpDeviceId = device.A2dpDeviceId,
                autoReconnect = _autoReconnect,
                prefillTargetMs = _bufferTargetMs
            });
            _runTask = Task.Run(() => RunAsync(device, runCts));
        }
    }

    public void Disable()
    {
        CancellationTokenSource cts = null;
        lock (_gate)
        {
            if (!_enabled || _stopRequested) return;
            _stopRequested = true;
            cts = _runCts;
        }
        _log.Info("engine-stop-requested", "Receiver stop requested", new { device = _device?.Name });
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    public EngineSnapshot Snapshot()
    {
        lock (_gate)
        {
            var bridge = _bridge;
            var output = bridge != null ? bridge.OutputInfo : _defaultOutput;

            return new EngineSnapshot(
                Enabled: _enabled,
                StopRequested: _stopRequested,
                SinkEnabled: _sinkEnabled,
                Opened: _opened,
                OpenAttempting: _openAttempting,
                CaptureActive: _captureActive,
                CaptureAttempting: _captureAttempting,
                Streaming: _streaming,
                DeviceName: _device?.Name ?? "",
                DeviceId: _device?.A2dpDeviceId ?? "",
                AutoReconnect: _autoReconnect,
                Failure: _failure,
                Output: output,
                OutputIsBridge: bridge != null,
                CaptureName: _captureName ?? "",
                Level: bridge?.CurrentPeak ?? 0f,
                BufferMs: bridge?.BufferMs ?? 0f,
                Bytes: bridge?.BytesReceived ?? 0,
                ReconnectAttempts: _reconnectAttempts);
        }
    }

    private async Task RunAsync(PhoneDevice device, CancellationTokenSource runCts)
    {
        var ct = runCts.Token;
        string stopReason = "unknown";

        try
        {
            while (!ct.IsCancellationRequested)
            {
                bool shouldStop = false;
                bool recreate = false;
                AudioPlaybackConnection conn = null;
                try
                {
                    try
                    {
                        conn = AudioPlaybackConnection.TryCreateFromId(device.A2dpDeviceId);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("connection-create-failed", "Could not create AudioPlaybackConnection", new { error = ex.Message, errorType = ex.GetType().Name });
                        conn = null;
                    }

                    if (conn == null)
                    {
                        SetFailure(new ReceiverFailure(ReceiverFailureKind.ConnectionCreateFailed, null));
                        if (!_autoReconnect)
                        {
                            stopReason = "create-failed";
                            shouldStop = true;
                        }
                        else
                        {
                            await Task.Delay(3000, ct);
                            continue;
                        }
                    }

                    if (!shouldStop)
                    {
                        conn.StateChanged += OnConnectionStateChanged;

                        try
                        {
                            _log.Info("sink-enabling", "Calling AudioPlaybackConnection.StartAsync (sink enabled)");
                            await conn.StartAsync();
                            lock (_gate) { _sinkEnabled = true; }
                            _log.Info("sink-enabled", "A2DP sink enabled (StartAsync completed)", new { state = conn.State.ToString() });
                        }
                        catch (Exception ex)
                        {
                            lock (_gate) { _sinkEnabled = false; }
                            SetFailure(new ReceiverFailure(ReceiverFailureKind.SinkEnableFailed, ex.Message));
                            _log.Error("sink-enable-failed", "StartAsync failed", new { error = ex.Message, errorType = ex.GetType().Name });
                            if (!_autoReconnect)
                            {
                                stopReason = "sink-enable-failed";
                                shouldStop = true;
                            }
                            else
                            {
                                await Task.Delay(3000, ct);
                                continue;
                            }
                        }
                    }

                    if (shouldStop) break;

                    bool everOpened = false;
                    bool attemptedOpen = false;

                    while (!ct.IsCancellationRequested)
                    {
                        AudioPlaybackConnectionState state;
                        try
                        {
                            state = conn.State;
                        }
                        catch (Exception ex)
                        {
                            SetFailure(new ReceiverFailure(ReceiverFailureKind.StateReadFailed, ex.Message));
                            _log.Error("state-read-failed", "Could not read AudioPlaybackConnection.State", new { error = ex.Message });
                            recreate = true;
                            break;
                        }

                        if (state == AudioPlaybackConnectionState.Opened)
                        {
                            if (!_opened) MarkOpened(conn);
                            everOpened = true;
                            attemptedOpen = false;
                            StartSupervisor(device, ct);
                            await Task.Delay(500, ct);
                            continue;
                        }

                        if (_opened) MarkClosed();
                        await StopSupervisorAsync();

                        if (everOpened)
                        {
                            if (!_autoReconnect)
                            {
                                SetFailure(new ReceiverFailure(ReceiverFailureKind.Disconnected, null));
                                stopReason = "disconnected";
                                shouldStop = true;
                                break;
                            }
                        }
                        else if (attemptedOpen && !_autoReconnect)
                        {
                            stopReason = "open-failed";
                            shouldStop = true;
                            break;
                        }

                        attemptedOpen = true;
                        lock (_gate) { _openAttempting = true; }
                        OpenOutcome outcome;
                        try
                        {
                            outcome = await TryOpenAsync(conn, ct);
                        }
                        finally
                        {
                            lock (_gate) { _openAttempting = false; }
                        }

                        if (outcome == OpenOutcome.Success)
                        {
                            await Task.Delay(200, ct);
                            continue;
                        }

                        _reconnectAttempts++;

                        if (outcome == OpenOutcome.TimedOut)
                        {
                            if (!_autoReconnect)
                            {
                                stopReason = "open-timeout";
                                shouldStop = true;
                            }
                            else
                            {
                                recreate = true;
                            }
                            break;
                        }

                        if (!_autoReconnect)
                        {
                            stopReason = "open-failed";
                            shouldStop = true;
                            break;
                        }

                        _log.Info("open-retry", "Connection still closed; retrying OpenAsync", new { delayMs = 2500, state = conn.State.ToString() });
                        await Task.Delay(2500, ct);
                    }

                    if (ct.IsCancellationRequested) break;
                    if (shouldStop) break;
                    if (recreate)
                    {
                        _log.Info("connection-recreate", "Recreating AudioPlaybackConnection after timeout/exception");
                        await Task.Delay(1000, ct);
                        continue;
                    }
                }
                finally
                {
                    await StopSupervisorAsync();
                    if (conn != null)
                    {
                        try { conn.StateChanged -= OnConnectionStateChanged; } catch { }
                        try { conn.Dispose(); } catch { }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            stopReason = "user";
        }
        catch (Exception ex)
        {
            stopReason = "error";
            SetFailure(new ReceiverFailure(ReceiverFailureKind.InternalError, ex.Message));
            _log.Error("engine-crashed", "Unhandled error in receiver loop", new { error = ex.ToString() });
        }
        finally
        {
            try { await StopSupervisorAsync(); } catch { }
            ReceiverFailure failure;
            lock (_gate)
            {
                _enabled = false;
                _stopRequested = false;
                _sinkEnabled = false;
                _opened = false;
                _openAttempting = false;
                _captureActive = false;
                _captureAttempting = false;
                _streaming = false;
                _bridge = null;
                _captureName = null;
                _openedAt = null;
                _runTask = null;
                _runCts = null;
                failure = _failure;
            }
            _log.Info("engine-stopped", "Receiver stopped", new { reason = stopReason, failure = failure?.Kind.ToString(), failureDetail = failure?.Detail });
            try { runCts.Dispose(); } catch { }
        }
    }

    private async Task<OpenOutcome> TryOpenAsync(AudioPlaybackConnection conn, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var openTask = conn.OpenAsync().AsTask();
            var winner = await Task.WhenAny(openTask, Task.Delay(TimeSpan.FromSeconds(30), ct));
            if (winner != openTask)
            {
                ct.ThrowIfCancellationRequested();
                _log.Warn("open-timeout", "OpenAsync did not finish within 30 seconds", new { elapsedMs = sw.ElapsedMilliseconds });
                SetFailure(new ReceiverFailure(ReceiverFailureKind.OpenTimeout, null));
                return OpenOutcome.TimedOut;
            }

            var result = await openTask;
            _log.Info("open-result", "OpenAsync completed", new
            {
                status = result.Status.ToString(),
                theState = conn.State.ToString(),
                elapsedMs = sw.ElapsedMilliseconds,
                extendedError = result.ExtendedError?.Message
            });

            if (result.Status == AudioPlaybackConnectionOpenResultStatus.Success)
            {
                SetFailure(null);
                return OpenOutcome.Success;
            }

            SetFailure(new ReceiverFailure(ReceiverFailureKind.OpenFailedStatus, result.Status.ToString()));
            return OpenOutcome.Failed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error("open-failed", "OpenAsync threw an exception", new { error = ex.Message, errorType = ex.GetType().Name, elapsedMs = sw.ElapsedMilliseconds });
            SetFailure(new ReceiverFailure(ReceiverFailureKind.OpenFailedException, ex.Message));
            return OpenOutcome.Failed;
        }
    }

    private void MarkOpened(AudioPlaybackConnection conn)
    {
        lock (_gate)
        {
            _opened = true;
            _openedAt = DateTimeOffset.Now;
            _failure = null;
            _reconnectAttempts = 0;
        }
        _log.Info("connection-opened", "AudioPlaybackConnection is Opened", new { state = conn.State.ToString(), openedAt = DateTimeOffset.Now.ToString("O") });
    }

    private void MarkClosed()
    {
        lock (_gate)
        {
            _opened = false;
            _openedAt = null;
            _captureActive = false;
            _captureAttempting = false;
            _streaming = false;
            _captureName = null;
            _bridge = null;
        }
        _log.Warn("connection-closed", "AudioPlaybackConnection is no longer Opened");
    }

    private void SetFailure(ReceiverFailure failure)
    {
        lock (_gate) { _failure = failure; }
    }

    private void OnConnectionStateChanged(AudioPlaybackConnection sender, object args)
    {
        try { _log.Info("state-changed", "AudioPlaybackConnection.StateChanged", new { state = sender.State.ToString() }); }
        catch { }
    }

    private void StartSupervisor(PhoneDevice device, CancellationToken appToken)
    {
        lock (_gate)
        {
            if (_supervisorTask != null) return;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(appToken);
            _supervisorCts = cts;
            _supervisorTask = Task.Run(() => SupervisorAsync(device.A2dpDeviceId, cts.Token));
        }
    }

    private async Task StopSupervisorAsync()
    {
        CancellationTokenSource cts;
        Task task;
        lock (_gate)
        {
            cts = _supervisorCts;
            task = _supervisorTask;
            _supervisorCts = null;
            _supervisorTask = null;
        }
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
        }
        if (task != null)
        {
            try { await task; } catch (OperationCanceledException) { } catch (Exception ex) { _log.Error("supervisor-stop-failed", "Supervisor ended with an error", new { error = ex.Message }); }
        }
        try { cts?.Dispose(); } catch { }
    }

    private async Task SupervisorAsync(string a2dpDeviceId, CancellationToken ct)
    {
        string captureId = null;
        string captureName = null;
        BridgeSession bridge = null;
        bool streamingLogged = false;
        bool captureWaitLogged = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (bridge != null)
                {
                    if (bridge.CaptureFailed)
                    {
                        string reason = bridge.CaptureFailureReason;
                        if (streamingLogged)
                        {
                            _log.Info("streaming-end", "Audio stream ended", new { reason = "capture-stopped" });
                            streamingLogged = false;
                        }
                        bridge.Dispose();
                        bridge = null;
                        lock (_gate)
                        {
                            _bridge = null;
                            _captureActive = false;
                            _captureAttempting = false;
                            _streaming = false;
                            _captureName = null;
                        }
                        _log.Warn("capture-stopped", "A2DP capture stopped unexpectedly; it will be restarted", new { reason });
                        captureId = null;
                        captureName = null;
                        await Task.Delay(500, ct);
                        continue;
                    }

                    bridge.EnsureOutputCurrent();
                    bool nowStreaming = bridge.HasRecentAudible(TimeSpan.FromMilliseconds(2500));
                    if (nowStreaming != streamingLogged)
                    {
                        streamingLogged = nowStreaming;
                        lock (_gate) { _streaming = nowStreaming; }
                        if (nowStreaming)
                        {
                            _log.Info("streaming-start", "Audio is being received from the iPhone", new
                            {
                                capture = bridge.CaptureName,
                                output = bridge.OutputInfo?.Name,
                                outputId = bridge.OutputInfo?.Id
                            });
                        }
                        else
                        {
                            _log.Info("streaming-end", "Audio is no longer being received (waiting for playback)", new { capture = bridge.CaptureName });
                        }
                    }

                    await Task.Delay(400, ct);
                    continue;
                }

                if (captureId == null)
                {
                    var found = A2dpEndpointLocator.TryFind(a2dpDeviceId, out var diagnostic);
                    if (found == null)
                    {
                        if (!captureWaitLogged)
                        {
                            _log.Info("capture-waiting", "Waiting for the hidden A2DP capture endpoint", new { diagnostic });
                            captureWaitLogged = true;
                        }
                        await Task.Delay(500, ct);
                        continue;
                    }

                    captureWaitLogged = false;
                    captureId = found.CaptureEndpointId;
                    captureName = found.CaptureName;
                    lock (_gate) { _captureName = captureName; }
                    _log.Info("capture-endpoint-found", "Hidden A2DP capture endpoint located", new
                    {
                        captureId,
                        captureName,
                        renderEndpointName = found.RenderEndpointName,
                        sessionIdentifier = found.SessionIdentifier
                    });
                }

                lock (_gate)
                {
                    _captureAttempting = true;
                    _captureActive = false;
                    _captureName = captureName;
                }

                var sw = Stopwatch.StartNew();
                try
                {
                    bridge = new BridgeSession(captureId, _log, _bufferTargetMs);
                    lock (_gate)
                    {
                        _bridge = bridge;
                        _captureAttempting = false;
                        _captureActive = true;
                        _captureName = captureName;
                        _streaming = false;
                    }
                    streamingLogged = false;
                    _log.Info("capture-ready", "Audio bridge is running", new
                    {
                        captureName,
                        elapsedMs = sw.ElapsedMilliseconds,
                        output = bridge.OutputInfo?.Name
                    });
                }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        _bridge = null;
                        _captureAttempting = false;
                        _captureActive = false;
                        _streaming = false;
                        _captureName = null;
                    }
                    _log.Warn("capture-start-failed", "Could not start A2DP capture; will retry", new
                    {
                        captureName,
                        elapsedMs = sw.ElapsedMilliseconds,
                        error = ex.Message,
                        errorType = ex.GetType().Name
                    });
                    try { bridge?.Dispose(); } catch { }
                    bridge = null;
                    captureId = null;
                    captureName = null;
                    await Task.Delay(2000, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (bridge != null)
            {
                try { bridge.Dispose(); } catch { }
            }
            if (streamingLogged)
            {
                _log.Info("streaming-end", "Audio stream ended", new { reason = "capture-stopped" });
            }
            lock (_gate)
            {
                _bridge = null;
                _captureActive = false;
                _captureAttempting = false;
                _streaming = false;
                _captureName = null;
            }
        }
    }

    private async Task MonitorOutputsAsync(CancellationToken ct)
    {
        string lastId = null;
        string lastWarning = null;
        while (!ct.IsCancellationRequested)
        {
            AudioEndpointInfo info = null;
            try { info = AudioEndpointInfo.TryReadDefault(); } catch { }

            lock (_gate) { _defaultOutput = info; }

            if (info == null)
            {
                if (!string.Equals(lastId, "<none>", StringComparison.Ordinal))
                {
                    _log.Warn("default-output", "No default media render endpoint is currently available");
                    lastId = "<none>";
                    lastWarning = null;
                }
            }
            else
            {
                if (!string.Equals(info.Id, lastId, StringComparison.OrdinalIgnoreCase))
                {
                    _log.Info("default-output", "Default media render endpoint", new
                    {
                        id = info.Id,
                        name = info.Name,
                        deviceName = info.DeviceName,
                        formFactor = info.FormFactorLabel,
                        isHeadphones = info.IsHeadphones,
                        muted = info.Muted,
                        volume = info.Volume
                    });
                    lastId = info.Id;
                }

                var warning = info.WarningText;
                if (!string.Equals(warning, lastWarning, StringComparison.Ordinal))
                {
                    if (warning != null)
                    {
                        _log.Warn("output-warning", warning, new { id = info.Id, name = info.Name, formFactor = info.FormFactorLabel, muted = info.Muted, volume = info.Volume });
                    }
                    lastWarning = warning;
                }
            }

            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        CancellationTokenSource runCts = null;
        lock (_gate)
        {
            runCts = _runCts;
        }
        try { runCts?.Cancel(); } catch { }
        try { _lifeCts.Cancel(); } catch { }
    }
}
