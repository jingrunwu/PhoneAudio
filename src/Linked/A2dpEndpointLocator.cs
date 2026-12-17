using System.Text.RegularExpressions;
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
/// render endpoint, then verified by its device-topology identity.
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
            diagnostic = $"sessions={sessionCount}, markers={markerCount}, no matching capture endpoint";
            return null;
        }
        catch (Exception ex)
        {
            diagnostic = $"error={ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }
}
