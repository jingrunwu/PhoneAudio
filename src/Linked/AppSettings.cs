using System.Text.Json;

namespace Linked;

public sealed class AppSettings
{
    public string SelectedDeviceId { get; set; }
    public bool AutoReconnect { get; set; } = true;
    public bool AutoConnectOnLaunch { get; set; } = false;
    public string ThemePreference { get; set; } = "auto";
    public int BufferMs { get; set; } = AudioProfile.DefaultBufferMs;
    public string AudioQuality { get; set; } = AudioProfile.QualityAuto;
    // Online album artwork (iTunes lookup). Default on: the user asked for
    // covers; the settings switch turns it off and the tooltip says what
    // is sent (artist/album/title) and that images are cached locally.
    public bool OnlineArtwork { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            settings.Normalize();
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Normalize()
    {
        BufferMs = AudioProfile.NormalizeBuffer(BufferMs);
        AudioQuality = AudioProfile.NormalizeQuality(AudioQuality);
    }

    public void Save(string path)
    {
        try
        {
            Normalize();
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Settings persistence is best-effort; never crash the app over it.
        }
    }
}
