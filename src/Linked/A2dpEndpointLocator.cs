using System.Text.RegularExpressions;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace Linked;

public sealed record A2dpCaptureEndpoint(
    string CaptureEndpointId,
    string CaptureName,
    string RenderEndpointName,
    string SessionIdentifier);

/// <summary>
/// Locates the hidden Windows capture endpoint that carries an A2DP source's audio.
/// Windows does not return that endpoint from normal capture endpoint enumeration.
/// The endpoint is found through the loopback session marker (%b{GUID}) on an active
/// render endpoint when one exists, then verified by its device-topology identity.
/// Windows' "Listen to this device" marker is not always present (and causes echo
/// when enabled), so active capture endpoints are also matched through the MMDevices
/// registry and the same topology check.
/// </summary>
public static class A2dpEndpointLocator
{
    private static readonly Regex SessionMarker = new(@"%b\{([0-9A-Fa-f-]{36})\}", RegexOptions.Compiled);

    public static A2dpCaptureEndpoint TryFind(string a2dpDeviceId, out string diagnostic)
    {
        diagnostic = "";
        if (string.IsNullOrEmpty(a2dpDeviceId))
        {
            diagnostic = "no A2DP device id";
            return null;
        }

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var renderDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            int sessionCount = 0;
            int markerCount = 0;
            foreach (var render in renderDevices)
            {
                try
                {
                    var sessions = render.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        string sessionId;
                        try { sessionId = sessions[i].GetSessionIdentifier; }
                        catch { continue; }
                        if (string.IsNullOrEmpty(sessionId)) continue;
                        sessionCount++;
                        var matches = SessionMarker.Matches(sessionId);
                        if (matches.Count == 0) continue;

                        var guidText = matches[^1].Groups[1].Value;
                        if (!Guid.TryParse(guidText, out var guid) || guid == Guid.Empty) continue;
                        markerCount++;

                        var captureId = $"{{0.0.1.00000000}}.{{{guid:D}}}";
                        MMDevice capture = null;
                        try
                        {
                            capture = enumerator.GetDevice(captureId);
                            if (capture == null || capture.State != DeviceState.Active) continue;

                            string connectedId;
                            try { connectedId = capture.DeviceTopology.GetConnector(0).ConnectedToDeviceId; }
                            catch { continue; }
                            if (string.IsNullOrEmpty(connectedId) ||
                                !connectedId.EndsWith(a2dpDeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            diagnostic = $"sessions={sessionCount}, markers={markerCount}, render={render.FriendlyName}, capture={capture.FriendlyName}";
                            return new A2dpCaptureEndpoint(captureId, capture.FriendlyName, render.FriendlyName, sessionId);
                        }
                        catch
                        {
                            // Try the next marker/session.
                        }
                        finally
                        {
                            capture?.Dispose();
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
            // The loopback marker is created by Windows' "Listen to this device"
            // path. That path must stay disabled or the same audio is played twice.
            // With Listen off, no marker exists even while the iPhone is streaming,
            // so fall back to the capture endpoints registered for this A2DP device.
            var fallback = TryFindFromRegistry(enumerator, a2dpDeviceId, out var fallbackDiagnostic);
            if (fallback != null)
            {
                diagnostic = $"sessions={sessionCount}, markers={markerCount}, {fallbackDiagnostic}";
                return fallback;
            }

            diagnostic = $"sessions={sessionCount}, markers={markerCount}, no matching capture endpoint; {fallbackDiagnostic}";
            return null;
        }
        catch (Exception ex)
        {
            diagnostic = $"error={ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }

    private static A2dpCaptureEndpoint TryFindFromRegistry(
        MMDeviceEnumerator enumerator,
        string a2dpDeviceId,
        out string diagnostic)
    {
        diagnostic = "registry: no matching capture endpoint";
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture");
            if (root == null)
            {
                diagnostic = "registry: MMDevices capture key missing";
                return null;
            }

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                if (!Guid.TryParse(subKeyName, out var guid) || guid == Guid.Empty)
                {
                    continue;
                }

                var captureId = $"{{0.0.1.00000000}}.{{{guid:D}}}";
                MMDevice capture = null;
                try
                {
                    capture = enumerator.GetDevice(captureId);
                    if (capture == null || capture.State != DeviceState.Active)
                    {
                        continue;
                    }

                    string connectedId;
                    try
                    {
                        connectedId = capture.DeviceTopology.GetConnector(0).ConnectedToDeviceId;
                    }
                    catch
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(connectedId) ||
                        !connectedId.EndsWith(a2dpDeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    diagnostic = $"registryCapture={capture.FriendlyName}";
                    return new A2dpCaptureEndpoint(captureId, capture.FriendlyName, "(registry)", "");
                }
                catch
                {
                    // An endpoint can disappear while enumerating; keep looking.
                }
                finally
                {
                    capture?.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            diagnostic = $"registry error={ex.GetType().Name}: {ex.Message}";
        }

        return null;
    }
}
