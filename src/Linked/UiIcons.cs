using System.Drawing;
using System.Windows.Forms;

namespace Linked;

/// <summary>
/// Loads the embedded PhoneAudio brand icons so the window, title bar, taskbar
/// and tray share one source.
/// </summary>
/// <remarks>
/// Icon pair (2026-12-27 blue bridge-arc over sound waves, transparent background):
/// <list type="bullet">
/// <item><description><see cref="BaseResource"/> — base mark (saturated blue bridge arc
/// over sound waves). Used for the window/title bar, Alt+Tab, taskbar,
/// the in-window brand row, and the tray while idle or streaming.</description></item>
/// <item><description><see cref="AttentionResource"/> — "needs attention" mark (same blue mark
/// with an amber exclamation badge). Tray only, while the app needs the user.</description></item>
/// </list>
/// Both ICOs embed the same 9 frames (16, 20, 24, 32, 40, 48, 64, 128, 256 px), so every
/// DPI/size request resolves to a real frame. Falls back to the system icon only if the
/// embedded resource is missing.
/// </remarks>
internal static class UiIcons
{
    public const string BaseResource = "Linked.Assets.PhoneAudio.ico";
    public const string AttentionResource = "Linked.Assets.PhoneAudioAttention.ico";

    /// <summary>Frame sizes embedded in both ICO resources.</summary>
    public static IReadOnlyList<Size> SupportedSizes { get; } = new Size[]
    {
        new(16, 16), new(20, 20), new(24, 24), new(32, 32), new(40, 40),
        new(48, 48), new(64, 64), new(128, 128), new(256, 256),
    };

    private static readonly Dictionary<string, Icon> Cache = new();

    /// <summary>Base brand icon at the shell's large icon size (window/title bar, Alt+Tab, taskbar).</summary>
    public static Icon App => For(BaseResource, SystemInformation.IconSize);

    /// <summary>Base brand icon at the shell's small icon size (tray while idle or streaming).</summary>
    public static Icon Small => For(BaseResource, SystemInformation.SmallIconSize);

    /// <summary>"Needs attention" icon at the shell's small icon size (tray only).</summary>
    public static Icon Attention => For(AttentionResource, SystemInformation.SmallIconSize);

    /// <summary>
    /// Single place to pick the tray icon: the attention variant while the app needs
    /// the user, otherwise the base small icon. Window and taskbar icons must always
    /// use <see cref="App"/> / <see cref="Small"/>.
    /// </summary>
    public static Icon Tray(bool needsAttention) => needsAttention ? Attention : Small;

    private static Icon For(string resourceName, Size size)
    {
        string key = resourceName + "@" + size.Width + "x" + size.Height;
        if (Cache.TryGetValue(key, out var cached)) return cached;

        using var stream = typeof(UiIcons).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            Cache[key] = SystemIcons.Application;
            return SystemIcons.Application;
        }
        var icon = new Icon(stream, size);
        Cache[key] = icon;
        return icon;
    }

    /// <summary>Draws the embedded brand icon into a bitmap for in-window brand marks.</summary>
    public static Bitmap ToBitmap(string resourceName, Size size)
    {
        var bmp = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        using var stream = typeof(UiIcons).Assembly.GetManifestResourceStream(resourceName);
        if (stream != null)
        {
            using var icon = new Icon(stream, size);
            g.DrawIcon(icon, new Rectangle(0, 0, bmp.Width, bmp.Height));
        }
        return bmp;
    }
}
