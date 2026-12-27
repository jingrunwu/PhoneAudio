using System.Drawing;
using Microsoft.Win32;

namespace Linked;

/// <summary>
/// Host-side colours for the native chrome around the WebView2 web shell: window/form
/// background (visible while the page loads), fallback label, DWM title bar and tray menu.
/// Page rendering is owned by the web shell's CSS; these colours only mirror the resolved theme.
/// </summary>
internal sealed class HostPalette
{
    public Color WindowBack { get; init; }
    public Color Text { get; init; }
    public Color TrayBack { get; init; }
    public Color TrayHover { get; init; }
    public Color TrayBorder { get; init; }
    public Color TrayText { get; init; }
    public Color TrayDisabled { get; init; }
    public Color TraySeparator { get; init; }

    public static HostPalette Light { get; } = new()
    {
        WindowBack = Color.FromArgb(0xF2, 0xF2, 0xF7),
        Text = Color.FromArgb(0x1D, 0x1D, 0x1F),
        TrayBack = Color.FromArgb(0xFB, 0xFB, 0xFD),
        TrayHover = Color.FromArgb(0xE8, 0xE8, 0xED),
        TrayBorder = Color.FromArgb(0xC9, 0xC9, 0xCE),
        TrayText = Color.FromArgb(0x1D, 0x1D, 0x1F),
        TrayDisabled = Color.FromArgb(0x6E, 0x6E, 0x73),
        TraySeparator = Color.FromArgb(0xD9, 0xD9, 0xDE),
    };

    public static HostPalette Dark { get; } = new()
    {
        WindowBack = Color.FromArgb(0x0B, 0x0F, 0x14),
        Text = Color.FromArgb(0xF5, 0xF5, 0xF7),
        TrayBack = Color.FromArgb(0x10, 0x18, 0x26),
        TrayHover = Color.FromArgb(0x33, 0x41, 0x55),
        TrayBorder = Color.FromArgb(0x64, 0x74, 0x8B),
        TrayText = Color.FromArgb(0xE2, 0xE8, 0xF0),
        TrayDisabled = Color.FromArgb(0x7C, 0x8C, 0xA3),
        TraySeparator = Color.FromArgb(0x2B, 0x3A, 0x52),
    };
}

internal static class HostTheme
{
    public const string Auto = "auto";
    public const string Light = "light";
    public const string Dark = "dark";

    /// <summary>Normalizes a stored/JS theme preference to auto | light | dark (defaults to auto).</summary>
    public static string Normalize(string preference)
    {
        if (string.Equals(preference, Dark, StringComparison.OrdinalIgnoreCase)) return Dark;
        if (string.Equals(preference, Light, StringComparison.OrdinalIgnoreCase)) return Light;
        return Auto;
    }

    public static HostPalette GetPalette(string resolved) =>
        string.Equals(resolved, Dark, StringComparison.OrdinalIgnoreCase) ? HostPalette.Dark : HostPalette.Light;

    /// <summary>Reads the Windows "app mode" (light/dark) preference for the current user.</summary>
    public static string ResolveSystemTheme()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0 ? Dark : Light;
            }
        }
        catch
        {
            // Fall back to light when the registry value cannot be read.
        }
        return Light;
    }

    public static string Resolve(string preference)
    {
        string normalized = Normalize(preference);
        return normalized == Auto ? ResolveSystemTheme() : normalized;
    }
}
