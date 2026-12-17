using NAudio.CoreAudioApi;

namespace Linked;

public sealed record AudioEndpointInfo(
    string Id,
    string Name,
    string DeviceName,
    string FormFactorLabel,
    bool IsHeadphones,
    bool Muted,
    float Volume,
    string RoleLabel)
{
    public string DisplayName => $"{Name}（{RoleLabel}）";

    public string WarningText
    {
        get
        {
            var issues = new List<string>();
            if (Muted) issues.Add("当前输出已静音");
            else if (Volume < 0.01f) issues.Add("当前输出音量为 0");
            if (!IsHeadphones) issues.Add($"Windows 将当前输出识别为“{FormFactorLabel}”，不是耳机");
            if (issues.Count == 0) return null;
            return string.Join("；", issues) + "。请在 Windows 声音设置中把耳机设为默认输出并取消静音。";
        }
    }

    public static AudioEndpointInfo TryReadDefault()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return Read(device, "媒体默认（Multimedia）");
        }
        catch
        {
            return null;
        }
    }

    public static AudioEndpointInfo Read(MMDevice device, string roleLabel)
    {
        string name = "（未知名称）";
        string deviceName = "";
        string formFactorLabel = "未知";
        bool isHeadphones = false;
        bool muted = false;
        float volume = 0f;

        try { name = device.FriendlyName ?? name; } catch { }
        try { deviceName = device.DeviceFriendlyName ?? ""; } catch { }
        try
        {
            var value = device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value;
            uint formFactor = Convert.ToUInt32(value);
            formFactorLabel = FormFactorName(formFactor);
            isHeadphones = formFactor is 3 or 5; // Headphones, Headset
        }
        catch { }

        try
        {
            var endpointVolume = device.AudioEndpointVolume;
            muted = endpointVolume.Mute;
            volume = endpointVolume.MasterVolumeLevelScalar;
        }
        catch { }

        return new AudioEndpointInfo(
            device.ID,
            name,
            deviceName,
            formFactorLabel,
            isHeadphones,
            muted,
            volume,
            roleLabel);
    }

    private static string FormFactorName(uint value) => value switch
    {
        0 => "远程网络设备",
        1 => "扬声器",
        2 => "线路输出",
        3 => "耳机",
        4 => "麦克风",
        5 => "耳麦",
        6 => "听筒",
        7 => "未知数字直通设备",
        8 => "SPDIF",
        9 => "数字音频显示设备",
        10 => "未知",
        _ => $"未知（{value}）"
    };
}
