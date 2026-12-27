using System.Drawing;

namespace Linked;

/// <summary>
/// Dark glass palette used by the PhoneAudio shell. Internal namespaces, data folders and
/// log filenames intentionally stay on the original "Linked" names for compatibility.
///
/// Direction A ("glass"): every surface keeps a flat semantic base token; glass is built from
/// a translucent top gloss band, a 1 DIP inner highlight stroke and a soft shadow painted by
/// <see cref="UiSurface"/>. Text always sits on the flat base token, so the contrast values in
/// artifacts/ui-preview/theme-lab/contrast-report.md remain exact. No system Mica is used.
/// </summary>
internal static class UiTheme
{
    // --- legacy names kept for compatibility (same values) ---
    public static readonly Color HeaderBack = Color.FromArgb(11, 18, 32);          // #0B1220
    public static readonly Color PageBack = Color.FromArgb(8, 13, 23);            // #080D17
    public static readonly Color CardBack = Color.FromArgb(16, 24, 38);           // #101826
    public static readonly Color CardAlt = Color.FromArgb(23, 34, 53);            // #172235
    public static readonly Color Border = Color.FromArgb(43, 58, 82);             // #2B3A52
    public static readonly Color Text = Color.FromArgb(226, 232, 240);            // #E2E8F0
    public static readonly Color Muted = Color.FromArgb(148, 163, 184);           // #94A3B8
    public static readonly Color Accent = Color.FromArgb(45, 212, 191);           // #2DD4BF (teal, kept)
    public static readonly Color AccentHover = Color.FromArgb(94, 234, 212);      // #5EEAD4
    public static readonly Color AccentDown = Color.FromArgb(20, 184, 166);       // #14B8A6
    public static readonly Color OnAccent = Color.FromArgb(4, 36, 38);            // #042426
    public static readonly Color Selection = Color.FromArgb(30, 58, 74);          // #1E3A4A
    // Stop-button reds: white label >= 4.8:1 on every state AND the solid fill keeps >= 3:1 against
    // CardBack (#101826) so the button boundary itself passes WCAG 1.4.11 (measured in contrast-report.md).
    public static readonly Color Danger = Color.FromArgb(201, 42, 42);            // #C92A2A (stop rest: white 5.46, card 3.26)
    public static readonly Color DangerHover = Color.FromArgb(220, 38, 38);       // #DC2626 (stop hover: white 4.83, card 3.68)
    public static readonly Color DangerDown = Color.FromArgb(196, 42, 42);        // #C42A2A (stop pressed: white 5.66, card 3.14)
    public static readonly Color DangerText = Color.FromArgb(248, 113, 113);      // #F87171 (error text / bar)
    public static readonly Color WarningBack = Color.FromArgb(63, 43, 20);        // #3F2B14
    public static readonly Color WarningFore = Color.FromArgb(253, 230, 138);     // #FDE68A
    public static readonly Color ButtonBack = Color.FromArgb(30, 41, 59);         // #1E293B
    public static readonly Color ButtonHover = Color.FromArgb(51, 65, 85);        // #334155
    public static readonly Color ButtonDown = Color.FromArgb(15, 23, 42);         // #0F172A
    public static readonly Color ButtonBorder = Color.FromArgb(100, 116, 139);    // #64748B
    public static readonly Color DisabledBack = Color.FromArgb(71, 85, 105);      // #475569 (legacy)
    public static readonly Color Track = Color.FromArgb(51, 65, 85);              // #334155
    public static readonly Color LogBack = Color.FromArgb(10, 16, 27);            // #0A101B
    public static readonly Color LogText = Color.FromArgb(203, 213, 225);         // #CBD5E1
    public static readonly Color HeaderText = Color.FromArgb(238, 244, 255);      // #EEF4FF
    public static readonly Color HeaderMuted = Color.FromArgb(160, 178, 202);     // #A0B2CA

    // --- semantic tokens (redesign): focus/disabled/warning/error/success surfaces ---
    public static readonly Color ControlHoverBorder = Color.FromArgb(148, 163, 184); // #94A3B8
    public static readonly Color FocusRing = Color.FromArgb(248, 250, 252);          // #F8FAFC
    public static readonly Color DisabledSurface = Color.FromArgb(23, 34, 53);       // #172235
    public static readonly Color DisabledBorder = Color.FromArgb(51, 65, 85);        // #334155
    public static readonly Color DisabledText = Color.FromArgb(124, 140, 163);       // #7C8CA3
    public static readonly Color ErrorSurface = Color.FromArgb(42, 18, 22);          // #2A1216
    public static readonly Color ErrorTitle = Color.FromArgb(252, 165, 165);         // #FCA5A5
    public static readonly Color ErrorBody = Color.FromArgb(254, 202, 202);          // #FECACA
    public static readonly Color WarningBody = Color.FromArgb(254, 243, 199);        // #FEF3C7
    public static readonly Color SuccessSurface = Color.FromArgb(11, 43, 42);        // #0B2B2A
    public static readonly Color SuccessText = Color.FromArgb(94, 234, 212);         // #5EEAD4

    // --- glass tokens (direction A): base surfaces the gloss is composited over ---
    public static readonly Color HeaderTop = Color.FromArgb(16, 26, 45);      // #101A2D glass header top
    public static readonly Color FooterTop = Color.FromArgb(13, 21, 37);      // #0D1525 glass footer top
    public static readonly Color InsetSurface = Color.FromArgb(9, 15, 25);    // #090F19 inset wells
    public static readonly Color GlassGloss = Color.FromArgb(34, 255, 255, 255);      // translucent top gloss band
    public static readonly Color GlassGlossSoft = Color.FromArgb(18, 255, 255, 255);  // soft gloss for busy/disabled
    public static readonly Color GlassStroke = Color.FromArgb(56, 255, 255, 255);     // 1 DIP inner highlight stroke
    public static readonly Color GlassShadow = Color.FromArgb(110, 0, 0, 0);          // tight soft shadow layer
    public static readonly Color GlassShadowSoft = Color.FromArgb(52, 0, 0, 0);       // outer soft shadow layer

    // --- action / stop semantics (solid red stop button) ---
    public static readonly Color StopBack = Danger;
    public static readonly Color StopHover = DangerHover;
    public static readonly Color StopDown = DangerDown;
    public static readonly Color OnDanger = Color.White;      // #FFFFFF on Danger* (5.46 / 4.83 / 5.66)
    public static readonly Color TextOnDanger = Color.White;

    // --- semantic aliases (same Color values as the legacy names above) ---
    public static readonly Color SurfacePage = PageBack;
    public static readonly Color SurfaceHeader = HeaderBack;
    public static readonly Color SurfaceCard = CardBack;
    public static readonly Color SurfaceRaised = CardAlt;
    public static readonly Color SurfaceControl = ButtonBack;
    public static readonly Color SurfaceControlHover = ButtonHover;
    public static readonly Color SurfaceControlPressed = ButtonDown;
    public static readonly Color SurfaceDisabled = DisabledSurface;
    public static readonly Color SurfaceError = ErrorSurface;
    public static readonly Color SurfaceWarning = WarningBack;
    public static readonly Color SurfaceSuccess = SuccessSurface;
    public static readonly Color SurfaceLog = LogBack;
    public static readonly Color BorderSubtle = Border;
    public static readonly Color BorderControl = ButtonBorder;
    public static readonly Color BorderControlHover = ControlHoverBorder;
    public static readonly Color BorderFocus = FocusRing;
    public static readonly Color BorderDisabled = DisabledBorder;
    public static readonly Color TextPrimary = Text;
    public static readonly Color TextSecondary = Muted;
    public static readonly Color TextDisabled = DisabledText;
    public static readonly Color TextError = DangerText;
    public static readonly Color TextErrorStrong = ErrorTitle;
    public static readonly Color TextWarning = WarningFore;
    public static readonly Color TextWarningBody = WarningBody;
    public static readonly Color TextLog = LogText;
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
