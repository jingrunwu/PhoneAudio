using System.Drawing;

namespace Linked;

/// <summary>
/// Dark palette used by the PhoneAudio shell. Internal namespaces, data folders and
/// log filenames intentionally stay on the original "Linked" names for compatibility.
/// </summary>
internal static class UiTheme
{
    public static readonly Color HeaderBack = Color.FromArgb(11, 18, 32);
    public static readonly Color PageBack = Color.FromArgb(8, 13, 23);
    public static readonly Color CardBack = Color.FromArgb(16, 24, 38);
    public static readonly Color CardAlt = Color.FromArgb(23, 34, 53);
    public static readonly Color Border = Color.FromArgb(43, 58, 82);
    public static readonly Color Text = Color.FromArgb(226, 232, 240);
    public static readonly Color Muted = Color.FromArgb(148, 163, 184);
    public static readonly Color Accent = Color.FromArgb(45, 212, 191);
    public static readonly Color AccentHover = Color.FromArgb(94, 234, 212);
    public static readonly Color AccentDown = Color.FromArgb(20, 184, 166);
    public static readonly Color OnAccent = Color.FromArgb(4, 36, 38);
    public static readonly Color Selection = Color.FromArgb(30, 58, 74);
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerHover = Color.FromArgb(239, 68, 68);
    public static readonly Color DangerDown = Color.FromArgb(185, 28, 28);
    public static readonly Color DangerText = Color.FromArgb(248, 113, 113);
    public static readonly Color WarningBack = Color.FromArgb(63, 43, 20);
    public static readonly Color WarningFore = Color.FromArgb(253, 230, 138);
    public static readonly Color ButtonBack = Color.FromArgb(30, 41, 59);
    public static readonly Color ButtonHover = Color.FromArgb(51, 65, 85);
    public static readonly Color ButtonDown = Color.FromArgb(15, 23, 42);
    public static readonly Color ButtonBorder = Color.FromArgb(71, 85, 105);
    public static readonly Color DisabledBack = Color.FromArgb(71, 85, 105);
    public static readonly Color Track = Color.FromArgb(51, 65, 85);
    public static readonly Color LogBack = Color.FromArgb(10, 16, 27);
    public static readonly Color LogText = Color.FromArgb(203, 213, 225);
    public static readonly Color HeaderText = Color.FromArgb(238, 244, 255);
    public static readonly Color HeaderMuted = Color.FromArgb(160, 178, 202);
}

/// <summary>Dark palette for the tray context menu.</summary>
internal sealed class DarkColorTable : ProfessionalColorTable
{
    public override Color MenuBorder => UiTheme.Border;
    public override Color MenuItemBorder => UiTheme.AccentDown;
    public override Color MenuItemSelected => UiTheme.ButtonHover;
    public override Color MenuItemSelectedGradientBegin => UiTheme.ButtonHover;
    public override Color MenuItemSelectedGradientEnd => UiTheme.ButtonHover;
    public override Color MenuItemPressedGradientBegin => UiTheme.ButtonDown;
    public override Color MenuItemPressedGradientMiddle => UiTheme.ButtonDown;
    public override Color MenuItemPressedGradientEnd => UiTheme.ButtonDown;
    public override Color ToolStripDropDownBackground => UiTheme.CardBack;
    public override Color ImageMarginGradientBegin => UiTheme.CardBack;
    public override Color ImageMarginGradientMiddle => UiTheme.CardBack;
    public override Color ImageMarginGradientEnd => UiTheme.CardBack;
    public override Color ToolStripBorder => UiTheme.Border;
    public override Color SeparatorDark => UiTheme.Border;
    public override Color SeparatorLight => UiTheme.Border;
}
