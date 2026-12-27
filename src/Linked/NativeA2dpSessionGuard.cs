using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Linked;

/// <summary>
/// Suppresses the second, Windows-owned rendering path for the same A2DP stream.
///
/// PhoneAudio renders the hidden A2DP capture endpoint itself (BridgeSession).
/// Windows can ALSO render that capture endpoint to a render device, either
/// through the native AudioPlaybackConnection session or through the
/// "Listen to this device" loopback. Both appear as an svchost session whose
/// identifier ends with %b{&lt;capture-endpoint-guid&gt;}. When that path is
/// audible the user hears the song twice: once directly and once delayed by
/// the bridge prefill buffer (echo / double sound).
///
/// The guard therefore, for this capture endpoint only:
///   1. turns "Listen to this device" off (endpoint property
///      {24dbb0fc-9311-4b3d-9cf0-18ff155639d4},1), and
///   2. mutes any render session carrying the %b{...} marker.
/// The bridge's own session (this process, no marker) is never touched.
/// Mute/Listen are intentionally left in the suppressed state when the
/// bridge stops: restoring them while the phone is still connected would
/// make the native path audible again after the user pressed stop, and the
/// next bridge start would briefly double-play. Both can be undone by the
/// user in the Windows volume mixer / sound control panel.
/// </summary>
public sealed class NativeA2dpSessionGuard : IDisposable
{
    private static readonly Guid ListenPropertyGuid = new("24dbb0fc-9311-4b3d-9cf0-18ff155639d4");

    private readonly AppLog _log;
    private readonly string _captureId;
    private readonly string _marker;
    private long _lastScanTicks;
    private long _lastListenCheckTicks;
    private bool _scanLogged;
    private bool? _listenEnabled;
    private volatile bool _disposed;

    public NativeA2dpSessionGuard(string captureId, AppLog log)
    {
        _captureId = captureId;
        _log = log;
        _marker = TryBuildMarker(captureId);
    }

    private static string TryBuildMarker(string captureId)
    {
        if (string.IsNullOrEmpty(captureId)) return null;
        int open = captureId.LastIndexOf('{');
        int close = captureId.LastIndexOf('}');
        if (open < 0 || close <= open) return null;
        string guidText = captureId.Substring(open + 1, close - open - 1);
        return Guid.TryParse(guidText, out Guid guid)
            ? "%b{" + guid.ToString("D").ToUpperInvariant() + "}"
            : null;
    }

    /// <summary>Idempotent; throttled unless <paramref name="force"/>.</summary>
    public void EnsureSuppressed(bool force = false)
    {
        if (_disposed || _marker == null) return;
        long now = Stopwatch.GetTimestamp();
        double sinceScan = (now - Volatile.Read(ref _lastScanTicks)) / (double)Stopwatch.Frequency;
        if (!force && sinceScan < 1.0) return;
        Volatile.Write(ref _lastScanTicks, now);

        double sinceListen = (now - Volatile.Read(ref _lastListenCheckTicks)) / (double)Stopwatch.Frequency;
        if (force || sinceListen >= 5.0)
        {
            Volatile.Write(ref _lastListenCheckTicks, now);
            try { DisableListenToThisDevice(); }
            catch (Exception ex)
            {
                _log.Warn("listen-disable-failed", "Could not check/disable Listen to this device on the A2DP capture endpoint", new { error = ex.Message });
            }
        }

        try { MuteNativeSessions(); }
        catch (Exception ex)
        {
            _log.Warn("native-session-scan-failed", "Could not scan render sessions for the native A2DP path", new { error = ex.Message });
        }
    }

    private void MuteNativeSessions()
    {
        using var enumerator = new MMDeviceEnumerator();
        var renderDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        var found = new List<object>();
        foreach (var render in renderDevices)
        {
            try
            {
                var sessions = render.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    string identifier;
                    try { identifier = session.GetSessionIdentifier; }
                    catch { continue; }
                    if (string.IsNullOrEmpty(identifier) ||
                        identifier.IndexOf(_marker, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    bool wasMuted;
                    float volume;
                    float peak;
                    uint pid;
                    string state;
                    try
                    {
                        wasMuted = session.SimpleAudioVolume.Mute;
                        volume = session.SimpleAudioVolume.Volume;
                        peak = session.AudioMeterInformation.MasterPeakValue;
                        pid = session.GetProcessID;
                        state = session.State.ToString();
                    }
                    catch { continue; }

                    found.Add(new
                    {
                        endpoint = render.FriendlyName,
                        pid,
                        name = SafeDisplayName(session),
                        state,
                        muted = wasMuted,
                        volume = Math.Round(volume, 3),
                        peak = Math.Round(peak, 5)
                    });

                    if (!wasMuted)
                    {
                        try
                        {
                            session.SimpleAudioVolume.Mute = true;
                            _log.Info("native-session-muted", "Muted the Windows native/Listen A2DP render session so only the bridge plays", new
                            {
                                endpoint = render.FriendlyName,
                                pid,
                                name = SafeDisplayName(session),
                                state,
                                volume = Math.Round(volume, 3),
                                peakBeforeMute = Math.Round(peak, 5),
                                captureId = _captureId
                            });
                        }
                        catch (Exception ex)
                        {
                            _log.Warn("native-session-mute-failed", "Could not mute the native A2DP render session", new { endpoint = render.FriendlyName, pid, error = ex.Message });
                        }
                    }
                }
            }
            catch
            {
                // A render endpoint can disappear while enumerating; keep looking.
            }
            finally
            {
                render?.Dispose();
            }
        }

        if (!_scanLogged)
        {
            _scanLogged = true;
            _log.Info("native-session-scan", "Native/Listen A2DP render sessions for this capture endpoint", new
            {
                captureId = _captureId,
                marker = _marker,
                count = found.Count,
                sessions = found
            });
        }
    }

    private static string SafeDisplayName(AudioSessionControl session)
    {
        try { return session.DisplayName ?? ""; } catch { return ""; }
    }

    private void DisableListenToThisDevice()
    {
        // NAudio exports its own MMDeviceEnumeratorComObject for the same CLSID;
        // creating via CLSID and casting straight to the interface avoids the
        // RCW being typed as NAudio's coclass wrapper.
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))); 
        IMMDevice device = null;
        IPropertyStore store = null;
        try
        {
            int hr = enumerator.GetDevice(_captureId, out device);
            if (hr != 0 || device == null)
            {
                if (_listenEnabled != null)
                {
                    _listenEnabled = null;
                    _log.Warn("listen-state-unknown", "Could not open the A2DP capture endpoint to check Listen to this device", new { hresult = hr });
                }
                return;
            }

            hr = device.OpenPropertyStore(2 /* STGM_READWRITE */, out store);
            if (hr != 0 || store == null)
            {
                _log.Warn("listen-state-unknown", "Could not open the A2DP capture endpoint property store", new { hresult = hr });
                return;
            }

            var key = new PropertyKeyCom { FmtId = ListenPropertyGuid, Pid = 1 };
            hr = store.GetValue(ref key, out PropVariantCom value);
            try
            {
                bool present = hr == 0 && value.Vt == 11 /* VT_BOOL */;
                bool enabled = present && value.BoolValue != 0;
                if (_listenEnabled != enabled || _listenEnabled == null)
                {
                    _log.Info("listen-state", "Listen to this device state on the A2DP capture endpoint", new
                    {
                        captureId = _captureId,
                        present,
                        enabled,
                        valueType = (int)value.Vt
                    });
                }
                _listenEnabled = enabled;
                if (!enabled) return;

                var off = new PropVariantCom { Vt = 11, BoolValue = 0 };
                hr = store.SetValue(ref key, ref off);
                if (hr == 0) hr = store.Commit();
                if (hr == 0)
                {
                    _listenEnabled = false;
                    _log.Info("listen-disabled", "Disabled Listen to this device on the A2DP capture endpoint; the bridge is the only playback path", new { captureId = _captureId });
                }
                else
                {
                    _log.Warn("listen-disable-failed", "SetValue for Listen to this device failed; native session mute still applies", new { hresult = hr });
                }
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            if (store != null) Marshal.ReleaseComObject(store);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }

    // ---- Minimal COM interop for IMMDevice property store ----

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariantCom pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKeyCom
    {
        public Guid FmtId;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariantCom
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public short BoolValue;
        [FieldOffset(8)] public IntPtr PointerValue;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKeyCom key);
        [PreserveSig] int GetValue(ref PropertyKeyCom key, out PropVariantCom value);
        [PreserveSig] int SetValue(ref PropertyKeyCom key, ref PropVariantCom value);
        [PreserveSig] int Commit();
    }
}
