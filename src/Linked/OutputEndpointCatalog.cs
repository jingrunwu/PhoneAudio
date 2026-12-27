using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Linked;

internal sealed record OutputEndpointInfo(
    string Id,
    string Name,
    string FormFactorLabel,
    bool IsHeadphones,
    int SampleRate,
    bool IsDefault);

/// <summary>
/// Reads the active render endpoints and changes the Windows default output. The
/// receiver itself does not own an app-level output choice: the bridge follows the
/// system default endpoint, so switching the system default is the single source of truth.
/// </summary>
internal static class OutputEndpointCatalog
{
    private const string PolicyConfigClassId = "870af99c-171d-4f9e-af0d-e63df40c2bc9";

    public static List<OutputEndpointInfo> EnumerateActive(out string error)
    {
        error = null;
        var result = new List<OutputEndpointInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string defaultId = null;
            try
            {
                using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = defaultDevice.ID;
            }
            catch
            {
            }

            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var info = AudioEndpointInfo.Read(device, "");
                        int sampleRate = 0;
                        try { sampleRate = device.AudioClient.MixFormat.SampleRate; } catch { }
                        result.Add(new OutputEndpointInfo(
                            info.Id,
                            info.Name,
                            info.FormFactorLabel,
                            info.IsHeadphones,
                            sampleRate,
                            !string.IsNullOrEmpty(defaultId) &&
                            string.Equals(info.Id, defaultId, StringComparison.OrdinalIgnoreCase)));
                    }
                    catch
                    {
                    }
                }
            }

            result.Sort((a, b) =>
            {
                int byDefault = b.IsDefault.CompareTo(a.IsDefault);
                if (byDefault != 0) return byDefault;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        return result;
    }

    public static bool TrySetDefault(string endpointId, out string error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(endpointId))
        {
            error = "输出设备标识为空";
            return false;
        }

        try
        {
            var type = Type.GetTypeFromCLSID(new Guid(PolicyConfigClassId));
            if (type == null)
            {
                error = "找不到 Windows 音频策略组件";
                return false;
            }

            var client = (IPolicyConfig)Activator.CreateInstance(type);
            try
            {
                // Console and Multimedia are the two roles Windows uses for the app's
                // default output. Communications stays under its own setting.
                int consoleResult = client.SetDefaultEndpoint(endpointId, 0);
                int multimediaResult = client.SetDefaultEndpoint(endpointId, 1);
                if (consoleResult < 0 || multimediaResult < 0)
                {
                    error = string.Format(
                        "SetDefaultEndpoint failed: Console=0x{0:X8}, Multimedia=0x{1:X8}",
                        consoleResult,
                        multimediaResult);
                    return false;
                }
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(client); } catch { }
            }

            using var enumerator = new MMDeviceEnumerator();
            using var current = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (!string.Equals(current.ID, endpointId, StringComparison.OrdinalIgnoreCase))
            {
                error = "Windows 没有把所选设备设为默认输出";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out int pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, uint role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
    }
}
