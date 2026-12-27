using System.Diagnostics;
using System.Globalization;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace Linked;

public sealed record AmsSnapshot(
    bool Connected,
    string Title,
    string Artist,
    string Album,
    string PlayerName,
    double ElapsedSeconds,
    double DurationSeconds,
    bool IsPlaying,
    IReadOnlyList<int> SupportedCommands,
    bool SeekUnsupported);

/// <summary>
/// Apple Media Service (AMS) client over BLE: now-playing metadata plus
/// RemoteCommand transport control (play/pause/previous/next) and
/// progress-bar seeking. AMS has no absolute-seek command (RemoteCommand
/// IDs run 0-13: Play, Pause, TogglePlayPause, NextTrack, PreviousTrack,
/// VolumeUp, VolumeDown, AdvanceRepeatMode, AdvanceShuffleMode,
/// SkipForward, SkipBackward, LikeTrack, DislikeTrack, BookmarkTrack);
/// SeekToAsync therefore closes the loop over SkipForward/SkipBackward,
/// whose jump size the iPhone media app decides. See SeekPlanner.
///
/// Verified on this machine 2026-12-27 (tools/AmsSpike): the iPhone does not
/// advertise AMS and its classic Bluetooth address cannot be opened as a BLE
/// device, but the strongest connectable Apple advertiser is the paired
/// iPhone; opening it by BLE address reports Paired=True and exposes the AMS
/// service 89D3502B-... with RemoteCommand / EntityUpdate / EntityAttribute
/// characteristics. Discovery therefore scans Apple advertisements, tries
/// candidates strongest-first, and only keeps a device that is paired AND
/// exposes AMS. Unpaired Apple advertisers are never queried for GATT
/// services beyond opening the device object to check pairing.
///
/// AMS gives no artwork. EntityUpdate notifications carry
/// [entityId, attributeId, flags, UTF-8 value].
/// </summary>
public sealed class AmsClient : IDisposable
{
    public const byte CommandPlay = 0;
    public const byte CommandPause = 1;
    public const byte CommandTogglePlayPause = 2;
    public const byte CommandNextTrack = 3;
    public const byte CommandPreviousTrack = 4;
    public const byte CommandSkipForward = 9;
    public const byte CommandSkipBackward = 10;

    private static readonly Guid AmsServiceUuid = new("89D3502B-0F36-433A-8EF4-C502AD55F8DC");
    private static readonly Guid RemoteCommandUuid = new("9B3C81D8-57B1-4A8A-B8DF-0E56F7CA51C2");
    private static readonly Guid EntityUpdateUuid = new("2F7CABCE-808D-411F-9A0C-BB92BA96C102");
    private static readonly Guid EntityAttributeUuid = new("C6B2F38C-23AB-46D8-A6AB-A3A870BBD5D7");

    private readonly AppLog _log;
    private readonly CancellationTokenSource _lifeCts = new();
    private readonly object _gate = new();
    private readonly HashSet<ulong> _rejectedAddresses = new();

    private BluetoothLEDevice _device;
    private GattDeviceService _service;
    private GattCharacteristic _remoteCommand;
    private GattCharacteristic _entityUpdate;
    private GattCharacteristic _entityAttribute;

    private bool _connected;
    private string _title = "";
    private string _artist = "";
    private string _album = "";
    private string _playerName = "";
    // PlaybackInfo elapsed is a point-in-time value; AMS only notifies on
    // change, so Snapshot interpolates from this base while playing.
    private double _elapsedSeconds;
    private double _playbackRate = 1;
    private long _elapsedStamp = Stopwatch.GetTimestamp();
    private double _durationSeconds;
    private bool _isPlaying;
    private List<int> _supportedCommands = new();
    private int _disposeOnce;
    // Measured SkipForward/SkipBackward jump sizes (seconds); 0 = unknown.
    private double _skipForwardStep;
    private double _skipBackwardStep;
    private int _seekGeneration;
    // Set when the current player advertises SkipForward/SkipBackward but
    // demonstrably ignores them (position does not move): dragging is
    // then disabled instead of pretending to seek. Reset when the player
    // or its supported-command set changes.
    private bool _seekUnsupported;

    public AmsClient(AppLog log)
    {
        _log = log;
        _ = Task.Run(() => RunAsync(_lifeCts.Token));
    }

    public AmsSnapshot Snapshot()
    {
        lock (_gate)
        {
            double elapsed = _elapsedSeconds;
            if (_isPlaying && _playbackRate > 0)
            {
                elapsed += _playbackRate * Stopwatch.GetElapsedTime(_elapsedStamp).TotalSeconds;
            }
            if (elapsed < 0) elapsed = 0;
            if (_durationSeconds > 0 && elapsed > _durationSeconds) elapsed = _durationSeconds;
            return new AmsSnapshot(
                _connected, _title, _artist, _album, _playerName,
                elapsed, _durationSeconds, _isPlaying,
                _supportedCommands.ToList(), _seekUnsupported);
        }
    }

    public async Task<bool> SendCommandAsync(byte command, string commandName)
    {
        GattCharacteristic characteristic;
        lock (_gate) { characteristic = _connected ? _remoteCommand : null; }
        if (characteristic == null)
        {
            _log.Warn("ams-command", "AMS command not sent: not connected", new { command = commandName, commandId = (int)command });
            return false;
        }
        try
        {
            var writer = new DataWriter();
            writer.WriteByte(command);
            GattWriteResult result = await characteristic.WriteValueWithResultAsync(writer.DetachBuffer());
            bool ok = result.Status == GattCommunicationStatus.Success;
            _log.Info("ams-command", ok ? "AMS command sent" : "AMS command failed", new
            {
                command = commandName,
                commandId = (int)command,
                status = result.Status.ToString(),
                protocolError = result.ProtocolError?.ToString()
            });
            return ok;
        }
        catch (Exception ex)
        {
            _log.Warn("ams-command", "AMS command threw", new { command = commandName, error = ex.Message });
            return false;
        }
    }

    // Drag-to-seek: repeatedly skip toward the target, measuring the real
    // jump after each command, until within half a skip interval. A newer
    // seek supersedes an in-flight one. Playback state is left untouched:
    // skipping while paused stays paused, while playing keeps playing.
    public async Task SeekToAsync(double targetSeconds)
    {
        int generation = Interlocked.Increment(ref _seekGeneration);
        AmsSnapshot start = Snapshot();
        if (!start.Connected || start.DurationSeconds <= 0)
        {
            _log.Warn("ams-seek", "Seek ignored: AMS not connected or duration unknown", new
            {
                targetSeconds = Math.Round(targetSeconds, 1),
                connected = start.Connected,
                durationSeconds = start.DurationSeconds
            });
            return;
        }
        double target = SeekPlanner.ClampTarget(targetSeconds, start.DurationSeconds);
        string trackKey = start.Album + "|" + start.DurationSeconds.ToString("F0", CultureInfo.InvariantCulture);
        _log.Info("ams-seek", "Seek started", new
        {
            targetSeconds = Math.Round(target, 1),
            fromSeconds = Math.Round(start.ElapsedSeconds, 1),
            durationSeconds = start.DurationSeconds,
            isPlaying = start.IsPlaying,
            supportedCommands = start.SupportedCommands.ToArray()
        });

        int skips = 0;
        int noMovement = 0;
        for (int iteration = 0; iteration < 40; iteration++)
        {
            if (generation != Volatile.Read(ref _seekGeneration)) return;
            AmsSnapshot snap = Snapshot();
            if (!snap.Connected) break;
            if (!string.Equals(trackKey,
                    snap.Album + "|" + snap.DurationSeconds.ToString("F0", CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                _log.Info("ams-seek", "Seek stopped: track changed", new { skips });
                return;
            }
            bool canForward = snap.SupportedCommands.Count == 0 ||
                              snap.SupportedCommands.Contains(CommandSkipForward);
            bool canBackward = snap.SupportedCommands.Count == 0 ||
                               snap.SupportedCommands.Contains(CommandSkipBackward);
            double stepForward, stepBackward;
            lock (_gate) { stepForward = _skipForwardStep; stepBackward = _skipBackwardStep; }
            SeekStep step = SeekPlanner.Decide(
                target - snap.ElapsedSeconds, stepForward, stepBackward, canForward, canBackward);
            if (step == SeekStep.None) break;

            double before = snap.ElapsedSeconds;
            bool wasPlaying = snap.IsPlaying;
            long stamp = Stopwatch.GetTimestamp();
            bool sent = await SendCommandAsync(
                step == SeekStep.Forward ? CommandSkipForward : CommandSkipBackward,
                step == SeekStep.Forward ? "skipForward" : "skipBackward").ConfigureAwait(false);
            if (!sent) break;
            skips++;
            // Give iOS/the app a moment to apply the skip, then read the
            // authoritative playback position back over EntityAttribute
            // instead of trusting interpolation.
            await Task.Delay(450).ConfigureAwait(false);
            await ReadPlaybackInfoAsync().ConfigureAwait(false);
            double wallSeconds = Stopwatch.GetElapsedTime(stamp).TotalSeconds;
            double after = Snapshot().ElapsedSeconds;
            double jump = after - before - (wasPlaying ? wallSeconds : 0);
            if (step == SeekStep.Backward) jump = -jump;
            lock (_gate)
            {
                if (step == SeekStep.Forward)
                    _skipForwardStep = SeekPlanner.LearnStep(_skipForwardStep, jump);
                else
                    _skipBackwardStep = SeekPlanner.LearnStep(_skipBackwardStep, jump);
            }
            _log.Info("ams-seek-step", "Seek skip applied", new
            {
                direction = step.ToString(),
                beforeSeconds = Math.Round(before, 1),
                afterSeconds = Math.Round(after, 1),
                jumpSeconds = Math.Round(jump, 1),
                targetSeconds = Math.Round(target, 1)
            });
            if (Math.Abs(jump) < 1)
            {
                // The app advertised skip but is not moving (or position
                // reporting is stale); do not spam commands at it.
                if (++noMovement >= 2)
                {
                    lock (_gate) { _seekUnsupported = true; }
                    _log.Warn("ams-seek-unsupported",
                        "Player ignores AMS skip commands; progress dragging disabled for this player",
                        new { player = Snapshot().PlayerName, direction = step.ToString() });
                    break;
                }
                await Task.Delay(600).ConfigureAwait(false);
                await ReadPlaybackInfoAsync().ConfigureAwait(false);
            }
            else
            {
                noMovement = 0;
            }
        }

        AmsSnapshot end = Snapshot();
        double learnedForward, learnedBackward;
        lock (_gate) { learnedForward = _skipForwardStep; learnedBackward = _skipBackwardStep; }
        _log.Info("ams-seek-done", "Seek finished", new
        {
            targetSeconds = Math.Round(target, 1),
            finalSeconds = Math.Round(end.ElapsedSeconds, 1),
            errorSeconds = Math.Round(end.ElapsedSeconds - target, 1),
            skips,
            skipForwardStepSeconds = Math.Round(learnedForward, 1),
            skipBackwardStepSeconds = Math.Round(learnedBackward, 1),
            isPlaying = end.IsPlaying
        });
    }

    // One-shot EntityAttribute read of Player playbackInfo, rebasing the
    // interpolated position. Used after each seek skip; the initial-read
    // path below does the same for every attribute on connect.
    private async Task ReadPlaybackInfoAsync()
    {
        GattCharacteristic attribute;
        lock (_gate) { attribute = _connected ? _entityAttribute : null; }
        if (attribute == null) return;
        try
        {
            var writer = new DataWriter();
            writer.WriteBytes(new byte[] { 0, 1 });
            GattWriteResult write = await attribute.WriteValueWithResultAsync(writer.DetachBuffer());
            if (write.Status != GattCommunicationStatus.Success) return;
            GattReadResult result = await attribute.ReadValueAsync(BluetoothCacheMode.Uncached);
            if (result.Status != GattCommunicationStatus.Success || result.Value == null) return;
            string value = Encoding.UTF8.GetString(ReadAll(result.Value));
            lock (_gate) { ApplyPlaybackInfo(value); }
        }
        catch
        {
            // A failed position read only costs one loop iteration; the
            // EntityUpdate notification for the skip usually lands anyway.
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                bool connected = await TryConnectOnceAsync(ct);
                if (connected)
                {
                    // Stay until the BLE link drops, then rediscover. The
                    // address can rotate, so always rescan after a drop.
                    while (!ct.IsCancellationRequested && IsDeviceConnected())
                    {
                        await Task.Delay(2000, ct);
                    }
                    _log.Info("ams-disconnected", "AMS BLE connection lost; will rediscover");
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Warn("ams-error", "AMS discovery/connect failed; will retry", new { error = ex.Message });
            }
            finally
            {
                CleanupConnection();
            }

            try { await Task.Delay(8000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private bool IsDeviceConnected()
    {
        lock (_gate)
        {
            try { return _connected && _device != null && _device.ConnectionStatus == BluetoothConnectionStatus.Connected; }
            catch { return false; }
        }
    }

    private async Task<bool> TryConnectOnceAsync(CancellationToken ct)
    {
        var candidates = await ScanAppleAdvertisersAsync(ct);
        foreach (var (address, rssi) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate) { if (_rejectedAddresses.Contains(address)) continue; }

            BluetoothLEDevice device = null;
            try
            {
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
                if (device == null) continue;
                bool paired;
                try { paired = device.DeviceInformation.Pairing.IsPaired; }
                catch { paired = false; }
                if (!paired)
                {
                    lock (_gate) { _rejectedAddresses.Add(address); }
                    _log.Info("ams-candidate-rejected", "Apple BLE advertiser is not paired; skipping", new { address = address.ToString("X12"), rssi });
                    device.Dispose();
                    continue;
                }

                GattDeviceServicesResult services = await device.GetGattServicesForUuidAsync(AmsServiceUuid, BluetoothCacheMode.Uncached);
                if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
                {
                    lock (_gate) { _rejectedAddresses.Add(address); }
                    _log.Info("ams-candidate-rejected", "Paired BLE device does not expose AMS; skipping", new { address = address.ToString("X12"), rssi, status = services.Status.ToString() });
                    device.Dispose();
                    continue;
                }

                GattDeviceService service = services.Services[0];
                GattCharacteristicsResult chars = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                if (chars.Status != GattCommunicationStatus.Success)
                {
                    service.Dispose();
                    device.Dispose();
                    continue;
                }
                GattCharacteristic remote = chars.Characteristics.FirstOrDefault(c => c.Uuid == RemoteCommandUuid);
                GattCharacteristic update = chars.Characteristics.FirstOrDefault(c => c.Uuid == EntityUpdateUuid);
                GattCharacteristic attribute = chars.Characteristics.FirstOrDefault(c => c.Uuid == EntityAttributeUuid);
                if (remote == null || update == null)
                {
                    service.Dispose();
                    device.Dispose();
                    continue;
                }

                remote.ValueChanged += OnRemoteCommandChanged;
                update.ValueChanged += OnEntityUpdateChanged;
                var remoteCccd = await remote.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.Notify);
                var updateCccd = await update.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.Notify);

                // Subscribe: Player(name, playbackInfo, volume),
                // Queue(index, count, shuffle, repeat),
                // Track(artist, album, title, duration).
                foreach (byte[] subscription in new[]
                {
                    new byte[] { 0, 0, 1, 2 },
                    new byte[] { 1, 0, 1, 2, 3 },
                    new byte[] { 2, 0, 1, 2, 3 }
                })
                {
                    var writer = new DataWriter();
                    writer.WriteBytes(subscription);
                    await update.WriteValueWithResultAsync(writer.DetachBuffer());
                }

                lock (_gate)
                {
                    _device = device;
                    _service = service;
                    _remoteCommand = remote;
                    _entityUpdate = update;
                    _entityAttribute = attribute;
                    _connected = true;
                    _seekUnsupported = false;
                }
                // The supported-command set only arrives by notification
                // when it changes, which may never happen in a session;
                // read the RemoteCommand value once so capability checks
                // (especially skip/seek) are based on fact, not absence.
                try
                {
                    GattReadResult supported = await remote.ReadValueAsync(BluetoothCacheMode.Uncached);
                    if (supported.Status == GattCommunicationStatus.Success && supported.Value != null)
                    {
                        byte[] bytes = ReadAll(supported.Value);
                        lock (_gate) { _supportedCommands = bytes.Select(b => (int)b).ToList(); }
                        _log.Info("ams-supported-commands", "AMS supported remote commands (initial read)",
                            new { commands = bytes.Select(b => (int)b).ToArray() });
                    }
                    else
                    {
                        // Expected on iOS: RemoteCommand is write+notify,
                        // so the set is only learned from notifications.
                        _log.Info("ams-supported-commands", "AMS supported commands not readable; waiting for notification",
                            new { status = supported.Status.ToString() });
                    }
                }
                catch (Exception ex)
                {
                    _log.Info("ams-supported-commands", "AMS supported commands read failed; waiting for notification",
                        new { error = ex.Message });
                }
                _log.Info("ams-connected", "AMS connected; now-playing and transport control available", new
                {
                    address = address.ToString("X12"),
                    rssi,
                    name = SafeName(device),
                    remoteCccd = remoteCccd.ToString(),
                    updateCccd = updateCccd.ToString()
                });
                // Subscribing does not replay current values: iOS only
                // notifies attributes when they change, so a track already
                // playing would keep duration/artist empty until the next
                // track. Read each subscribed attribute once up front.
                if (attribute != null)
                {
                    _ = ReadInitialAttributesAsync(attribute);
                }
                return true;
            }
            catch (OperationCanceledException)
            {
                device?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                _log.Warn("ams-candidate-failed", "AMS candidate connect failed", new { address = address.ToString("X12"), rssi, error = ex.Message });
                device?.Dispose();
            }
        }
        return false;
    }

    private async Task<List<(ulong Address, short Rssi)>> ScanAppleAdvertisersAsync(CancellationToken ct)
    {
        var best = new Dictionary<ulong, short>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, args) =>
        {
            try
            {
                if (!args.IsConnectable) return;
                if (!args.Advertisement.ManufacturerData.Any(m => m.CompanyId == 0x004C)) return;
                lock (best)
                {
                    if (!best.TryGetValue(args.BluetoothAddress, out short current) ||
                        args.RawSignalStrengthInDBm > current)
                    {
                        best[args.BluetoothAddress] = args.RawSignalStrengthInDBm;
                    }
                }
            }
            catch { }
        };
        watcher.Start();
        try { await Task.Delay(6000, ct); }
        finally { try { watcher.Stop(); } catch { } }
        lock (best)
        {
            return best
                .Where(kv => kv.Value >= -75)
                .OrderByDescending(kv => kv.Value)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
        }
    }

    private void OnRemoteCommandChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] bytes = ReadAll(args.CharacteristicValue);
            lock (_gate)
            {
                _supportedCommands = bytes.Select(b => (int)b).ToList();
                _seekUnsupported = false;
            }
            _log.Info("ams-supported-commands", "AMS supported remote commands", new { commands = bytes.Select(b => (int)b).ToArray() });
        }
        catch { }
    }

    private void OnEntityUpdateChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] bytes = ReadAll(args.CharacteristicValue);
            if (bytes.Length < 3) return;
            int entity = bytes[0];
            int attribute = bytes[1];
            string value = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            bool changed = false;
            lock (_gate)
            {
                switch (entity, attribute)
                {
                    case (0, 0):
                        changed = SetIfChanged(ref _playerName, value);
                        if (changed) _seekUnsupported = false;
                        break;
                    case (0, 1): changed = ApplyPlaybackInfo(value); break;
                    case (2, 0): changed = SetIfChanged(ref _artist, value); break;
                    case (2, 1): changed = SetIfChanged(ref _album, value); break;
                    case (2, 2): changed = SetIfChanged(ref _title, value); break;
                    case (2, 3):
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double duration) &&
                            Math.Abs(duration - _durationSeconds) > 0.01)
                        {
                            _durationSeconds = duration;
                            changed = true;
                        }
                        break;
                }
            }
            if (changed && entity == 2 && attribute == 2)
            {
                AmsSnapshot snap = Snapshot();
                _log.Info("ams-now-playing", "AMS now playing", new { title = snap.Title, artist = snap.Artist, album = snap.Album, durationSeconds = snap.DurationSeconds });
            }
        }
        catch { }
    }

    // Caller holds _gate. Same mapping as OnEntityUpdateChanged, used for
    // the one-shot EntityAttribute reads after connecting.
    private bool ApplyAttributeLocked(int entity, int attribute, string value)
    {
        switch (entity, attribute)
        {
            case (0, 0): return SetIfChanged(ref _playerName, value);
            case (0, 1): return ApplyPlaybackInfo(value);
            case (2, 0): return SetIfChanged(ref _artist, value);
            case (2, 1): return SetIfChanged(ref _album, value);
            case (2, 2): return SetIfChanged(ref _title, value);
            case (2, 3):
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double duration) &&
                    Math.Abs(duration - _durationSeconds) > 0.01)
                {
                    _durationSeconds = duration;
                    return true;
                }
                return false;
            default: return false;
        }
    }

    private async Task ReadInitialAttributesAsync(GattCharacteristic attribute)
    {
        // Player(name, playbackInfo), Track(artist, album, title, duration).
        (int Entity, int Attribute)[] wanted = { (0, 0), (0, 1), (2, 0), (2, 1), (2, 2), (2, 3) };
        int read = 0;
        foreach ((int entity, int attr) in wanted)
        {
            try
            {
                var writer = new DataWriter();
                writer.WriteBytes(new byte[] { (byte)entity, (byte)attr });
                GattWriteResult write = await attribute.WriteValueWithResultAsync(writer.DetachBuffer());
                if (write.Status != GattCommunicationStatus.Success) continue;
                GattReadResult result = await attribute.ReadValueAsync(BluetoothCacheMode.Uncached);
                if (result.Status != GattCommunicationStatus.Success || result.Value == null) continue;
                string value = Encoding.UTF8.GetString(ReadAll(result.Value));
                lock (_gate) { ApplyAttributeLocked(entity, attr, value); }
                read++;
            }
            catch { /* absent attribute (nothing playing) answers an ATT error; skip */ }
        }
        AmsSnapshot snap = Snapshot();
        _log.Info("ams-attribute-read", "AMS initial attributes read", new
        {
            read,
            title = snap.Title,
            artist = snap.Artist,
            durationSeconds = snap.DurationSeconds,
            elapsedSeconds = Math.Round(snap.ElapsedSeconds, 1),
            isPlaying = snap.IsPlaying
        });
    }

    private bool ApplyPlaybackInfo(string value)
    {
        // "playbackState,playbackRate,elapsedTime"; state 0=paused, 1=playing.
        string[] parts = value.Split(',');
        bool changed = false;
        if (parts.Length >= 1 && int.TryParse(parts[0], out int state))
        {
            bool playing = state == 1;
            if (playing != _isPlaying) { _isPlaying = playing; changed = true; }
        }
        if (parts.Length >= 2 &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) &&
            rate >= 0 && rate <= 4)
        {
            _playbackRate = rate;
        }
        if (parts.Length >= 3 &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double elapsed) &&
            elapsed >= 0)
        {
            // Always rebase: this elapsed was true when iOS sent it, and
            // Snapshot interpolates forward from here while playing.
            if (Math.Abs(elapsed - _elapsedSeconds) > 0.5) changed = true;
            _elapsedSeconds = elapsed;
            _elapsedStamp = Stopwatch.GetTimestamp();
        }
        return changed;
    }

    private static bool SetIfChanged(ref string field, string value)
    {
        if (string.Equals(field, value, StringComparison.Ordinal)) return false;
        field = value;
        return true;
    }

    private static byte[] ReadAll(IBuffer buffer)
    {
        var reader = DataReader.FromBuffer(buffer);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }

    private static string SafeName(BluetoothLEDevice device)
    {
        try { return device.Name ?? ""; } catch { return ""; }
    }

    private void CleanupConnection()
    {
        BluetoothLEDevice device;
        GattDeviceService service;
        GattCharacteristic remote;
        GattCharacteristic update;
        lock (_gate)
        {
            device = _device;
            service = _service;
            remote = _remoteCommand;
            update = _entityUpdate;
            _device = null;
            _service = null;
            _remoteCommand = null;
            _entityUpdate = null;
            _entityAttribute = null;
            _connected = false;
            _isPlaying = false;
            _supportedCommands = new List<int>();
            _seekUnsupported = false;
        }
        try { if (remote != null) remote.ValueChanged -= OnRemoteCommandChanged; } catch { }
        try { if (update != null) update.ValueChanged -= OnEntityUpdateChanged; } catch { }
        try { service?.Dispose(); } catch { }
        try { device?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeOnce, 1) != 0) return;
        try { _lifeCts.Cancel(); } catch { }
        CleanupConnection();
        try { _lifeCts.Dispose(); } catch { }
    }
}
