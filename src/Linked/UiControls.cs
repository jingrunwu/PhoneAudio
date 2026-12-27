using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Linked;

internal static class UiPalette
{
    public static Color ToneColor(string tone) => tone switch
    {
        "receiving" => UiTheme.Accent,
        "busy" => UiTheme.WarningFore,
        "warn" => UiTheme.WarningFore,
        "error" => UiTheme.ErrorTitle,
        "done" => UiTheme.Text,
        "active" => UiTheme.Accent,
        _ => UiTheme.HeaderText
    };

    public static Color NodeDotColor(string tone) => tone switch
    {
        "active" => UiTheme.Accent,
        "warn" => UiTheme.WarningFore,
        "error" => UiTheme.DangerText,
        "done" => UiTheme.Muted,
        _ => UiTheme.Muted // idle / unknown: neutral grey-blue ring (>= 3:1 on card; was Border)
    };

    public static Color NodeTextColor(string tone) => tone switch
    {
        "active" => UiTheme.Accent,
        "warn" => UiTheme.WarningFore,
        "error" => UiTheme.ErrorTitle,
        "done" => UiTheme.Text,
        _ => UiTheme.Muted
    };

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) { path.AddRectangle(r); return path; }
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal enum UiButtonKind { Primary, Secondary, Danger, Busy }

/// <summary>
/// Self-drawn glass button. Inherits <see cref="Button"/> (fully owner-painted) so UI Automation exposes
/// AutomationId = Name, ControlType.Button and InvokePattern; UIA Invoke routes through <see cref="OnClick"/>,
/// which raises both Click and the legacy <see cref="Clicked"/> event.
/// Reserved external focus ring, full rest/hover/pressed/disabled/checked-by-kind states and a busy state.
/// Danger = solid red stop button (white text); Busy = busy look (ignores hover/pressed, keeps focus).
/// </summary>
internal sealed class UiButton : Button
{
    private bool _hover, _down, _keyDown;
    private UiButtonKind _kind = UiButtonKind.Secondary;

    public UiButtonKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            UpdateCursor();
            Invalidate();
        }
    }

    /// <summary>Alias of <see cref="Kind"/>; callers can also use <see cref="SetVariant"/>.</summary>
    public UiButtonKind Variant
    {
        get => _kind;
        set => Kind = value;
    }

    public void SetKind(UiButtonKind kind) => Kind = kind;

    public void SetVariant(UiButtonKind variant) => Kind = variant;

    public event EventHandler Clicked;

    public UiButton(string text)
    {
        Text = text;
        Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        AutoSize = false;
        FlatStyle = FlatStyle.Standard;
        UseVisualStyleBackColor = false;
        TabStop = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AccessibleRole = AccessibleRole.PushButton;
        UpdateCursor();
    }

    /// <summary>
    /// Single activation choke point: mouse-up, Enter/Space and UI Automation Invoke (PerformClick -> OnClick)
    /// all arrive here, so <see cref="Clicked"/> fires exactly once per activation.
    /// </summary>
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Clicked?.Invoke(this, e);
    }

    public override string Text
    {
        get => base.Text;
        set { base.Text = value ?? ""; Invalidate(); }
    }

    private bool Interactive => Enabled && _kind != UiButtonKind.Busy;

    private void UpdateCursor()
    {
        if (!Enabled) { _hover = false; _down = false; _keyDown = false; }
        Cursor = Interactive ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    // Mouse down/up deliberately do NOT call base: Button.OnMouseUp would raise OnClick a second time.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { if (!Focused) Focus(); _down = true; Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool wasDown = _down;
        _down = false;
        Invalidate();
        if (wasDown && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && Enabled)
            OnClick(EventArgs.Empty);
    }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) { _down = false; Invalidate(); } base.OnMouseCaptureChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; _down = false; _keyDown = false; UpdateCursor(); Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _keyDown = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (!_keyDown)
            {
                _keyDown = true;
                Invalidate();
                OnClick(EventArgs.Empty);
            }
            return; // skip Button's built-in Space handling (would raise OnClick again on key-up)
        }
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { _keyDown = false; Invalidate(); e.Handled = true; return; }
        base.OnKeyUp(e);
    }
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);

    protected override void OnPaint(PaintEventArgs e)
    {
        Color parentColor = BackColor;
        if (parentColor == SystemColors.Control && Parent != null && Parent.BackColor != Color.Transparent)
            parentColor = Parent.BackColor;
        DrawButton(e.Graphics, ClientRectangle, Kind, Enabled, Focused, _hover, _down || _keyDown, Font, Text, parentColor, DeviceDpi / 96f);
    }

    public static void DrawButton(Graphics g, Rectangle bounds, UiButtonKind kind, bool enabled, bool focused, bool hover, bool down, Font font, string text, Color parentColor, float s)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var clear = new SolidBrush(parentColor)) g.FillRectangle(clear, bounds);
        if (bounds.Width < 10 || bounds.Height < 10) return;

        bool interactive = enabled && kind != UiButtonKind.Busy;
        bool hov = interactive && hover && !down;
        bool prs = interactive && down;

        Color back, fore, border;
        if (!enabled)
        {
            back = UiTheme.DisabledSurface; fore = UiTheme.DisabledText; border = UiTheme.DisabledBorder;
        }
        else if (kind == UiButtonKind.Primary)
        {
            back = prs ? UiTheme.AccentDown : hov ? UiTheme.AccentHover : UiTheme.Accent;
            fore = UiTheme.OnAccent;
            border = Color.FromArgb(90, 255, 255, 255);
        }
        else if (kind == UiButtonKind.Danger)
        {
            back = prs ? UiTheme.DangerDown : hov ? UiTheme.DangerHover : UiTheme.Danger;
            fore = UiTheme.OnDanger;
            border = Color.FromArgb(90, 255, 255, 255);
        }
        else if (kind == UiButtonKind.Busy)
        {
            back = UiTheme.DisabledSurface; fore = UiTheme.DisabledText; border = UiTheme.DisabledBorder;
        }
        else
        {
            back = prs ? UiTheme.ButtonDown : hov ? UiTheme.ButtonHover : UiTheme.ButtonBack;
            fore = UiTheme.Text;
            border = prs ? UiTheme.ButtonBorder : hov ? UiTheme.ControlHoverBorder : UiTheme.ButtonBorder;
        }

        // Focus ring lives in the outer 0..2 DIP band; the body is inset 5 DIP when focused (3 DIP gap),
        // so the white ring never touches a teal button body. Unfocused body is inset 1 DIP.
        float inset = focused ? 5f * s : 1f * s;
        var body = new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2f, bounds.Height - inset * 2f);
        if (body.Width < 4f || body.Height < 4f) return;
        float radius = 6f * s;

        // soft shadow peeking 1 DIP below the body (enabled action buttons only)
        if (enabled && kind != UiButtonKind.Busy)
        {
            using var shadowPath = UiPalette.RoundedRect(new RectangleF(body.X, body.Y + 1f * s, body.Width, body.Height), radius);
            using var shadowBrush = new SolidBrush(Color.FromArgb(80, 0, 0, 0));
            g.FillPath(shadowBrush, shadowPath);
        }

        float gloss = !enabled || kind == UiButtonKind.Busy ? 2f : prs ? 2f : hov ? 7f : 6f;
        UiSurface.DrawGlass(g, body, back, border, radius, s, true, gloss);

        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        using (var textBrush = new SolidBrush(fore))
            g.DrawString(text ?? "", font, textBrush, new RectangleF(body.X + 5f * s, body.Y, Math.Max(1f, body.Width - 10f * s), body.Height), sf);

        if (focused)
        {
            var ring = new RectangleF(bounds.X + 1f * s, bounds.Y + 1f * s, bounds.Width - 2f * s, bounds.Height - 2f * s);
            using var pen = new Pen(UiTheme.FocusRing, Math.Max(2f, 2f * s));
            using var path = UiPalette.RoundedRect(ring, 8f * s);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>
/// Dark glass card: flat semantic body + translucent top gloss + 1 DIP inner highlight + 1 DIP edge,
/// with an optional soft drop shadow (reserved 4 DIP at the bottom when <see cref="Elevated"/>).
/// A semantic 4 DIP edge accent bar is drawn when <see cref="EdgeWidth"/> &gt; 1.
/// </summary>
internal class UiCard : Panel
{
    private Color _edgeColor = UiTheme.Border;
    private int _edgeWidth = 1;
    private float _cornerRadius = 8f;
    private bool _elevated = true;
    private bool _glassHighlight = true;

    public Color EdgeColor
    {
        get => _edgeColor;
        set { if (_edgeColor != value) { _edgeColor = value; Invalidate(); } }
    }

    public int EdgeWidth
    {
        get => _edgeWidth;
        set { if (_edgeWidth != value) { _edgeWidth = value; Invalidate(); } }
    }

    public float CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0f, value); Invalidate(); }
    }

    public bool Elevated
    {
        get => _elevated;
        set { if (_elevated != value) { _elevated = value; Invalidate(); } }
    }

    public bool GlassHighlight
    {
        get => _glassHighlight;
        set { if (_glassHighlight != value) { _glassHighlight = value; Invalidate(); } }
    }

    public UiCard()
    {
        BackColor = UiTheme.CardBack;
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? UiTheme.PageBack);
        float s = DeviceDpi / 96f;
        int shadow = _elevated ? (int)Math.Round(4f * s) : 0;
        var body = new RectangleF(1f, 1f, Width - 3f, Height - 3f - shadow);
        if (body.Width <= 2f || body.Height <= 2f) return;
        if (shadow > 0) UiSurface.DrawSoftShadow(g, body, _cornerRadius * s, s, 4);
        UiSurface.DrawGlass(g, body, BackColor, _edgeColor, _cornerRadius * s, s, _edgeWidth > 0, _glassHighlight ? 10f : 0f);
        if (_edgeWidth > 1)
        {
            var bar = new RectangleF(body.X + 4f * s, body.Y + 8f * s, 4f * s, Math.Max(0f, body.Height - 16f * s));
            using var path = UiPalette.RoundedRect(bar, 2f * s);
            using var brush = new SolidBrush(_edgeColor);
            g.FillPath(brush, path);
        }
    }
}

/// <summary>
/// Self-drawn glass checkbox row: 18 DIP box + label, whole row clickable, external white focus ring,
/// full rest/hover/pressed/checked/disabled states.
/// </summary>
internal sealed class UiCheckBox : CheckBox
{
    private bool _hover, _down;

    public UiCheckBox(string text)
    {
        Text = text;
        AutoSize = false;
        ForeColor = UiTheme.Text;
        BackColor = UiTheme.PageBack;
        Font = new Font("Microsoft YaHei UI", 9F);
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    private void UpdateCursor()
    {
        if (!Enabled) { _hover = false; _down = false; }
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; _down = false; UpdateCursor(); Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        bool enabled = Enabled;
        bool focused = Focused && enabled;
        bool hover = _hover && enabled;
        bool down = _down && enabled;

        // Subtle row wash on hover / pressed (rounded, kept inside the row).
        if (enabled && (hover || down))
        {
            var row = new RectangleF(1.5f * s, 1.5f * s, Width - 3f * s, Height - 3f * s);
            using var rowPath = UiPalette.RoundedRect(row, 6f * s);
            using var wash = new SolidBrush(down
                ? UiSurface.Blend(BackColor, UiTheme.ButtonDown, 0.7f)
                : UiSurface.Blend(BackColor, UiTheme.ButtonHover, 0.45f));
            g.FillPath(wash, rowPath);
        }

        if (focused)
        {
            var ring = new RectangleF(1f * s, 1f * s, Width - 2f * s, Height - 2f * s);
            using var pen = new Pen(UiTheme.FocusRing, Math.Max(2f, 2f * s));
            using var path = UiPalette.RoundedRect(ring, 8f * s);
            g.DrawPath(pen, path);
        }

        float box = 18f * s;
        float left = (focused ? 6f : 2f) * s;
        var boxRect = new RectangleF(left, (Height - box) / 2f, box, box);

        Color fill, border, check;
        if (!enabled)
        {
            fill = UiTheme.DisabledSurface;
            border = UiTheme.DisabledBorder;
            check = UiTheme.DisabledText;
        }
        else if (Checked)
        {
            fill = down ? UiTheme.AccentDown : hover ? UiTheme.AccentHover : UiTheme.Accent;
            border = Color.FromArgb(90, 255, 255, 255);
            check = UiTheme.OnAccent;
        }
        else
        {
            fill = down ? UiTheme.ButtonDown : hover ? UiTheme.ButtonHover : UiTheme.ButtonBack;
            border = hover ? UiTheme.ControlHoverBorder : UiTheme.ButtonBorder;
            check = Color.Transparent;
        }

        UiSurface.DrawGlass(g, boxRect, fill, border, 4f * s, s, true, enabled ? 5f : 0f);

        if (Checked)
        {
            using var pen = new Pen(check, Math.Max(2f, 2.5f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(boxRect.X + box * 0.24f, boxRect.Y + box * 0.52f),
                new PointF(boxRect.X + box * 0.43f, boxRect.Y + box * 0.72f),
                new PointF(boxRect.X + box * 0.77f, boxRect.Y + box * 0.30f),
            });
        }

        var textRect = new Rectangle((int)(boxRect.Right + 8f * s), 0, Math.Max(0, Width - (int)(boxRect.Right + 8f * s) - (int)(4f * s)), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, enabled ? UiTheme.Text : UiTheme.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Primary status dot (12 DIP) drawn beside the main status label, with a soft tonal halo.</summary>
internal sealed class StatusDot : Control
{
    public string Tone { get; set; } = "neutral";

    public StatusDot()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        float d = Math.Min(12f * s, Math.Min(Width, Height));
        var r = new RectangleF((Width - d) / 2f, (Height - d) / 2f, d, d);
        Color color = UiPalette.ToneColor(Tone);
        if (Tone != "neutral")
        {
            var halo = RectangleF.Inflate(r, 2.5f * s, 2.5f * s);
            using var haloPath = UiPalette.RoundedRect(halo, halo.Width / 2f);
            using var haloBrush = new SolidBrush(Color.FromArgb(44, color));
            g.FillPath(haloBrush, haloPath);
        }
        using (var path = UiPalette.RoundedRect(r, d / 2f))
        using (var brush = new SolidBrush(color))
            g.FillPath(brush, path);
        using (var path = UiPalette.RoundedRect(r, d / 2f))
        using (var pen = new Pen(Tone == "neutral" ? UiTheme.Muted : Color.FromArgb(96, 255, 255, 255), Math.Max(1f, (float)Math.Round(s))))
            g.DrawPath(pen, path);
    }
}

/// <summary>Legacy WinForms chain node; the live web shell no longer consumes this control.</summary>
internal sealed record UiChainNode(string Label, string Value, string Tone);

/// <summary>Five-node causal chain: solid dot = passed, hollow = pending, amber outline = in progress.</summary>
internal sealed class ChainPanel : Control
{
    public UiChainNode[] Nodes { get; set; } = Array.Empty<UiChainNode>();

    public ChainPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        AccessibleRole = AccessibleRole.Grouping;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        int n = Nodes.Length;
        if (n == 0) return;
        float colW = Width / (float)n;
        float dot = 12 * s;
        float cy = 12 * s;
        using var titleFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        using var labelFont = new Font("Microsoft YaHei UI", 9F);
        for (int i = 0; i < n; i++)
        {
            var node = Nodes[i];
            float cx = colW * i + colW / 2f;
            if (i < n - 1)
            {
                using var pen = new Pen(UiTheme.Border, Math.Max(1, (int)Math.Round(s)));
                g.DrawLine(pen, cx + dot / 2 + 6 * s, cy, cx + colW - dot / 2 - 6 * s, cy);
            }
            var dr = new RectangleF(cx - dot / 2, cy - dot / 2, dot, dot);
            bool hollow = node.Tone == "idle" || node.Tone == "warn";
            Color tone = UiPalette.NodeDotColor(node.Tone);
            if (hollow)
            {
                using var path = UiPalette.RoundedRect(dr, dot / 2);
                using var pen = new Pen(tone, Math.Max(1.5f, 2 * s));
                g.DrawPath(pen, path);
            }
            else
            {
                var halo = RectangleF.Inflate(dr, 2.5f * s, 2.5f * s);
                using (var hp = UiPalette.RoundedRect(halo, halo.Width / 2f))
                using (var hb = new SolidBrush(Color.FromArgb(40, tone)))
                    g.FillPath(hb, hp);
                UiSurface.DrawGlass(g, dr, tone, Color.FromArgb(90, 255, 255, 255), dot / 2, s, true, 4f * s);
            }
            var valueRect = new Rectangle((int)(colW * i), (int)(24 * s), (int)colW, (int)(24 * s));
            TextRenderer.DrawText(g, node.Value, titleFont, valueRect, UiPalette.NodeTextColor(node.Tone),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var labelRect = new Rectangle((int)(colW * i), (int)(46 * s), (int)colW, (int)(18 * s));
            TextRenderer.DrawText(g, node.Label, labelFont, labelRect, UiTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>16 DIP icon for alert bars (circle "!" for error, triangle "!" for warning).</summary>
internal sealed class AlertGlyph : Control
{
    public bool IsError { get; set; }

    public AlertGlyph()
    {
        TabStop = false;
        AccessibleName = "";
        AccessibleRole = AccessibleRole.Graphic;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var color = IsError ? UiTheme.DangerText : UiTheme.WarningFore;
        float size = Math.Min(16 * s, Math.Min(Width, Height));
        float x = (Width - size) / 2f, y = (Height - size) / 2f;
        using var pen = new Pen(color, Math.Max(1.5f, 1.6f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (IsError)
        {
            g.DrawEllipse(pen, x + 1, y + 1, size - 3, size - 3);
        }
        else
        {
            g.DrawPolygon(pen, new[] { new PointF(x + size / 2, y + 1), new PointF(x + size - 1, y + size - 2), new PointF(x + 1, y + size - 2) });
        }
        g.DrawLine(pen, x + size / 2, y + size * 0.34f, x + size / 2, y + size * 0.60f);
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x + size / 2 - 1.2f * s, y + size * 0.70f, 2.4f * s, 2.4f * s);
    }
}

/// <summary>
/// Single-line glass alert bar: semantic surface (error/warning) + 4 DIP left accent bar + 16 DIP glyph,
/// title, body and optional secondary action button.
/// </summary>
internal sealed class AlertBar : UiCard
{
    public Label TitleLabel { get; }
    public Label BodyLabel { get; }
    public UiButton ActionButton { get; }
    public AlertGlyph Glyph { get; }
    public bool IsError { get; private set; }

    public AlertBar()
    {
        Padding = new Padding(0);
        BackColor = UiTheme.CardBack;
        Elevated = false;
        Visible = false;
        AccessibleRole = AccessibleRole.Alert;
        TitleLabel = new Label { AutoSize = true, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), ForeColor = UiTheme.ErrorTitle, UseMnemonic = false, BackColor = Color.Transparent };
        BodyLabel = new Label { AutoSize = false, Font = new Font("Microsoft YaHei UI", 10F), ForeColor = UiTheme.ErrorBody, UseMnemonic = false, BackColor = Color.Transparent };
        Glyph = new AlertGlyph { BackColor = UiTheme.CardBack };
        ActionButton = new UiButton("打开声音设置") { Kind = UiButtonKind.Secondary, BackColor = UiTheme.CardBack };
        Controls.Add(Glyph);
        Controls.Add(TitleLabel);
        Controls.Add(BodyLabel);
        Controls.Add(ActionButton);
        BackColorChanged += (_, _) =>
        {
            ActionButton.BackColor = BackColor;
            Glyph.BackColor = BackColor;
            Invalidate();
        };
    }

    public void Apply(UiAlert alert, Font bodyFont)
    {
        IsError = alert.IsError;
        BackColor = IsError ? UiTheme.ErrorSurface : UiTheme.WarningBack;
        EdgeColor = IsError ? UiTheme.DangerText : UiTheme.WarningFore;
        EdgeWidth = 4;
        TitleLabel.ForeColor = IsError ? UiTheme.ErrorTitle : UiTheme.WarningFore;
        BodyLabel.ForeColor = IsError ? UiTheme.ErrorBody : UiTheme.WarningBody;
        Glyph.IsError = IsError;
        Glyph.Invalidate();
        TitleLabel.Text = alert.Title;
        BodyLabel.Text = alert.Body;
        ActionButton.Text = alert.ActionLabel ?? "";
        ActionButton.Visible = alert.Action != UiAction.None;
        ActionButton.Kind = UiButtonKind.Secondary;
        ActionButton.BackColor = BackColor;
        Glyph.BackColor = BackColor;
        AccessibleName = (IsError ? "错误：" : "警告：") + alert.Title;
        AccessibleDescription = alert.Body;
        PerformLayout();
    }
}

/// <summary>
/// Collapsible row header (40 DIP) with Enter/Space, hover/pressed states and an external focus ring.
/// Inherits <see cref="Button"/> (fully owner-painted) so UI Automation exposes AutomationId = Name,
/// ControlType.Button and InvokePattern; UIA Invoke routes through <see cref="OnClick"/> -> <see cref="Toggled"/>.
/// </summary>
internal sealed class CollapseHeader : Button
{
    private bool _expanded, _hover, _down;

    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            UpdateAccessible();
            Invalidate();
        }
    }

    public string Caption { get; set; } = "技术详情与最近事件";
    public string RightText { get; set; } = "";

    public event EventHandler Toggled;

    public CollapseHeader()
    {
        Height = 40;
        TabStop = true;
        Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        AutoSize = false;
        FlatStyle = FlatStyle.Standard;
        UseVisualStyleBackColor = false;
        AccessibleRole = AccessibleRole.PushButton;
        Cursor = Cursors.Hand;
        UpdateAccessible();
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    /// <summary>Single activation choke point: mouse-up, Enter/Space and UIA Invoke all raise Toggled once.</summary>
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Toggled?.Invoke(this, e);
    }

    private void UpdateAccessible()
    {
        AccessibleName = (string.IsNullOrEmpty(Caption) ? "技术详情与最近事件" : Caption) + (_expanded ? "，已展开" : "，已折叠");
        AccessibleDescription = _expanded ? "按 Enter 折叠，隐藏原始状态和最近事件。" : "按 Enter 展开，查看原始状态和最近事件。";
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    // Mouse down/up deliberately do NOT call base: Button.OnMouseUp would raise OnClick a second time.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled) { _down = true; if (!Focused) Focus(); Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool wasDown = _down;
        _down = false;
        Invalidate();
        if (wasDown && Enabled && ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
    }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) { _down = false; Invalidate(); } base.OnMouseCaptureChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; _down = false; Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && Enabled)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            OnClick(EventArgs.Empty);
            return; // skip Button's built-in Space handling (would raise OnClick again on key-up)
        }
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; return; }
        base.OnKeyUp(e);
    }
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        bool enabled = Enabled;
        bool hover = _hover && enabled;
        bool down = _down && enabled;

        if (hover || down)
        {
            var row = new RectangleF(2f * s, 2f * s, Width - 4f * s, Height - 4f * s);
            using (var path = UiPalette.RoundedRect(row, 6f * s))
            using (var brush = new SolidBrush(down ? UiTheme.ButtonDown : UiTheme.ButtonBack))
                g.FillPath(brush, path);
            using (var path = UiPalette.RoundedRect(row, 6f * s))
            using (var pen = new Pen(down ? UiTheme.ButtonBorder : UiTheme.Border, Math.Max(1f, (float)Math.Round(s))))
                g.DrawPath(pen, path);
        }

        if (Focused && enabled)
        {
            var ring = new RectangleF(1f * s, 1f * s, Width - 2f * s, Height - 2f * s);
            using var pen = new Pen(UiTheme.FocusRing, Math.Max(2f, 2f * s));
            using var path = UiPalette.RoundedRect(ring, 8f * s);
            g.DrawPath(pen, path);
        }

        float cy = Height / 2f;
        float ax = 14f * s;
        Color chevron = !enabled ? UiTheme.DisabledText : (hover || down ? UiTheme.Text : UiTheme.Muted);
        using (var pen = new Pen(chevron, Math.Max(1.5f, 1.8f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (_expanded) g.DrawLines(pen, new[] { new PointF(ax - 4f * s, cy - 2f * s), new PointF(ax, cy + 2f * s), new PointF(ax + 4f * s, cy - 2f * s) });
            else g.DrawLines(pen, new[] { new PointF(ax - 2f * s, cy - 4f * s), new PointF(ax + 2f * s, cy), new PointF(ax - 2f * s, cy + 4f * s) });
        }

        int rightReserve = 0;
        if (!string.IsNullOrEmpty(RightText))
        {
            using var rightFont = new Font("Microsoft YaHei UI", 9F);
            var size = TextRenderer.MeasureText(g, RightText, rightFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            rightReserve = Math.Min((int)(Width * 0.45f), size.Width + (int)(10f * s));
            TextRenderer.DrawText(g, RightText, rightFont, new Rectangle((int)(Width - 14f * s - rightReserve), 0, rightReserve, Height), enabled ? UiTheme.Muted : UiTheme.DisabledText,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        int textX = (int)(ax + 12f * s);
        int textW = Math.Max(0, (int)(Width - ax - 24f * s - rightReserve));
        TextRenderer.DrawText(g, Caption, Font, new Rectangle(textX, 0, textW, Height), enabled ? UiTheme.Text : UiTheme.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Level meter with bordered glass track (&gt;=3:1 vs card), teal fill (amber when warn) and a soft top gloss.</summary>
internal sealed class LevelMeter : Control
{
    private float _value;
    private bool _warn;

    public string Tint { get; set; } = "active";

    public float Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0f, 1f);
            if (Math.Abs(value - _value) > 0.005f) { _value = value; Invalidate(); }
        }
    }

    public bool Warn { get => _warn; set { if (_warn != value) { _warn = value; Invalidate(); } } }

    public LevelMeter()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Height = 20;
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = "手机音频电平";
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        float h = 8f * s;
        float top = (Height - h) / 2f;
        var track = new RectangleF(1.5f * s, top, Math.Max(1f, Width - 3f * s), h);
        using (var path = UiPalette.RoundedRect(track, h / 2f))
        using (var brush = new SolidBrush(UiTheme.ButtonBack))
            g.FillPath(brush, path);
        using (var path = UiPalette.RoundedRect(track, h / 2f))
        using (var pen = new Pen(UiTheme.ButtonBorder, Math.Max(1f, (float)Math.Round(s))))
            g.DrawPath(pen, path);

        float fillW = Math.Max(0f, track.Width * _value);
        if (fillW > 0.5f)
        {
            float w = Math.Min(track.Width, Math.Max(fillW, h));
            var fill = new RectangleF(track.X + 1.5f * s, top + 1.5f * s, Math.Max(1f, w - 3f * s), h - 3f * s);
            Color fillColor = _warn ? UiTheme.WarningFore : UiTheme.Accent;
            using (var path = UiPalette.RoundedRect(fill, fill.Height / 2f))
            using (var brush = new SolidBrush(fillColor))
                g.FillPath(brush, path);
            float gx = fill.X + fill.Height / 2f;
            float gx2 = fill.Right - fill.Height / 2f;
            if (gx2 > gx)
            {
                using var glossPen = new Pen(Color.FromArgb(96, 255, 255, 255), Math.Max(1f, 0.9f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(glossPen, gx, fill.Y + fill.Height * 0.30f, gx2, fill.Y + fill.Height * 0.30f);
            }
        }
    }
}

/// <summary>Read-only, focusable glass log reader with an external focus ring.</summary>
internal sealed class LogView : Panel
{
    private readonly List<(string Time, string Level, string Message)> _entries = new();
    private int _firstVisible;
    private int _scrollPos;
    private const int MaxVisibleLines = 9;

    public int Count => _entries.Count;
    public event EventHandler EntriesChanged;

    public LogView()
    {
        TabStop = true;
        BackColor = UiTheme.LogBack;
        ForeColor = UiTheme.LogText;
        Font = new Font("Consolas", 9.5F);
        AccessibleRole = AccessibleRole.Document;
        AccessibleName = "最近事件日志，只读，共 0 条";
        AccessibleDescription = "只读。可用方向键或 PageUp/PageDown 滚动，Ctrl+C 复制。完整日志在“打开日志目录”。";
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    public void SetEntries(List<(string Time, string Level, string Message)> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        if (!Focused)
        {
            _firstVisible = 0;
        }
        AccessibleName = $"最近事件日志，只读，共 {_entries.Count} 条";
        // Let screen readers/UIA clients know the exposed name changed when the entry count changes.
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        Invalidate();
        EntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Panel (unlike bare Control) advertises UI Automation provider support, so WinForms answers
    /// WM_GETOBJECT(UiaRootObjectId) with the accessible object instead of letting UIA fall back to the
    /// generic HWND provider (which exposed this control as an unnamed Pane).
    /// </summary>
    protected override AccessibleObject CreateAccessibilityInstance() => new LogViewAccessibleObject(this);

    private sealed class LogViewAccessibleObject : ControlAccessibleObject
    {
        private readonly LogView _owner;

        public LogViewAccessibleObject(LogView owner) : base(owner)
        {
            _owner = owner;
        }

        public override string Name
        {
            get => string.IsNullOrEmpty(_owner.AccessibleName) ? base.Name : _owner.AccessibleName;
            set => base.Name = value;
        }

        public override AccessibleRole Role => AccessibleRole.Document;

        public override string Description => string.IsNullOrEmpty(_owner.AccessibleDescription) ? base.Description : _owner.AccessibleDescription;

        public override AccessibleStates State
        {
            get
            {
                AccessibleStates state = base.State;
                if (_owner.Enabled)
                {
                    state |= AccessibleStates.Focusable | AccessibleStates.Selectable;
                }
                state |= AccessibleStates.ReadOnly;
                if (_owner.Focused) state |= AccessibleStates.Focused;
                return state;
            }
        }
    }

    private int VisibleLines => Math.Max(1, (Height - 16) / LineHeight);
    private int LineHeight => (int)Math.Ceiling(Font.GetHeight(DeviceDpi));

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnResize(EventArgs e) { ClampScroll(); Invalidate(); base.OnResize(e); }

    private void ClampScroll()
    {
        int max = Math.Max(0, _entries.Count - VisibleLines);
        if (_firstVisible < 0) _firstVisible = 0;
        if (_firstVisible > max) _firstVisible = max;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int max = Math.Max(0, _entries.Count - VisibleLines);
        _firstVisible = Math.Clamp(_firstVisible - Math.Sign(e.Delta) * 3, 0, max);
        _scrollPos = _firstVisible;
        Invalidate();
        base.OnMouseWheel(e);
    }

    /// <summary>
    /// Keep navigation keys inside the log reader (arrow/Page/Home/End scroll the entries) instead of
    /// letting the form treat them as dialog keys and move focus to a sibling control.
    /// </summary>
    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Up:
            case Keys.Down:
            case Keys.PageUp:
            case Keys.PageDown:
            case Keys.Home:
            case Keys.End:
                return true;
        }
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int max = Math.Max(0, _entries.Count - VisibleLines);
        switch (e.KeyCode)
        {
            case Keys.Down: _firstVisible = Math.Min(max, _firstVisible + 1); break;
            case Keys.Up: _firstVisible = Math.Max(0, _firstVisible - 1); break;
            case Keys.PageDown: _firstVisible = Math.Min(max, _firstVisible + VisibleLines); break;
            case Keys.PageUp: _firstVisible = Math.Max(0, _firstVisible - VisibleLines); break;
            case Keys.End: _firstVisible = max; break;
            case Keys.Home: _firstVisible = 0; break;
            case Keys.C:
                if (e.Control) CopyAll(e);
                return;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
        Invalidate();
    }

    private void CopyAll(KeyEventArgs e)
    {
        if (_entries.Count == 0) return;
        var sb = new System.Text.StringBuilder();
        foreach (var entry in _entries)
        {
            sb.Append(entry.Time).Append(' ');
            if (entry.Level == "warn" || entry.Level == "error") sb.Append('[').Append(entry.Level).Append("] ");
            sb.Append(entry.Message).AppendLine();
        }
        try { Clipboard.SetText(sb.ToString()); e.Handled = true; } catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? UiTheme.CardBack);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        bool focused = Focused;
        var outer = new RectangleF(1f * s, 1f * s, Width - 2f * s, Height - 2f * s);
        var inner = focused
            ? new RectangleF(5f * s, 5f * s, Width - 10f * s, Height - 10f * s)
            : outer;
        if (focused)
        {
            using var pen = new Pen(UiTheme.FocusRing, Math.Max(2f, 2f * s));
            using var path = UiPalette.RoundedRect(outer, 8f * s);
            g.DrawPath(pen, path);
        }
        UiSurface.DrawGlass(g, inner, UiTheme.LogBack, UiTheme.Border, 6f * s, s, true, 5f);

        var textArea = new Rectangle((int)(inner.X + 12f * s), (int)(inner.Y + 8f * s), (int)(inner.Width - 24f * s), (int)(inner.Height - 16f * s));
        if (_entries.Count == 0)
        {
            using var emptyFont = new Font("Microsoft YaHei UI", 9F);
            TextRenderer.DrawText(g, "暂无事件", emptyFont, textArea, UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            return;
        }
        ClampScroll();
        int lineH = LineHeight;
        int y = textArea.Y;
        for (int i = _firstVisible; i < _entries.Count && y + lineH <= textArea.Bottom + 2; i++, y += lineH)
        {
            var entry = _entries[i];
            string prefix = entry.Time + " ";
            if (entry.Level == "warn" || entry.Level == "error") prefix += "[" + entry.Level + "] ";
            TextRenderer.DrawText(g, prefix, Font, new Rectangle(textArea.X, y, textArea.Width, lineH), UiTheme.LogText,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int prefixW = TextRenderer.MeasureText(g, prefix, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            var msgColor = entry.Level == "error" ? UiTheme.DangerText : entry.Level == "warn" ? UiTheme.WarningFore : UiTheme.LogText;
            TextRenderer.DrawText(g, entry.Message, Font, new Rectangle(textArea.X + prefixW, y, Math.Max(0, textArea.Width - prefixW), lineH), msgColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        // thin scrollbar indicator
        int total = _entries.Count, visible = VisibleLines;
        if (total > visible)
        {
            float trackH = inner.Height - 12f * s;
            float thumbH = Math.Max(16f * s, trackH * visible / total);
            float thumbY = inner.Y + 6f * s + (trackH - thumbH) * (_firstVisible / (float)Math.Max(1, total - visible));
            using var brush = new SolidBrush(UiTheme.ButtonBorder);
            using var path = UiPalette.RoundedRect(new RectangleF(inner.Right - 10f * s, thumbY, 4f * s, thumbH), 2f * s);
            g.FillPath(brush, path);
        }
    }
}

/// <summary>
/// Dark glass combo box for DropDownList + OwnerDrawFixed usage: the closed field (background, text,
/// chevron, hover/open/focus/disabled states) and the dropdown list background are painted with
/// UiTheme tokens instead of the system white field. Still a real ComboBox, so Name → AutomationId,
/// SelectionPattern, keyboard navigation (arrows/F4/Alt+Down/Enter) and DrawItem stay native.
/// </summary>
internal sealed class UiComboBox : ComboBox
{
    private const int WM_PAINT = 0x000F;
    private const int WM_ERASEBKGND = 0x0014;
    private const int WM_CTLCOLORLISTBOX = 0x0134;
    private const int WM_PRINT = 0x0317;
    private const int WM_PRINTCLIENT = 0x0318;

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public int fErase;
        public Rectangle rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int colorRef);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private bool _hover;
    private IntPtr _listBrush;

    public UiComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        ItemHeight = 24;
        BackColor = UiTheme.ButtonBack;
        ForeColor = UiTheme.Text;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_ERASEBKGND)
        {
            m.Result = (IntPtr)1;
            return;
        }
        if (m.Msg == WM_PAINT && DropDownStyle == ComboBoxStyle.DropDownList && IsHandleCreated)
        {
            PAINTSTRUCT ps;
            IntPtr hdc = BeginPaint(Handle, out ps);
            try
            {
                using (var g = Graphics.FromHdc(hdc))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    PaintField(g, ClientRectangle, DeviceDpi / 96f);
                }
            }
            finally
            {
                EndPaint(Handle, ref ps);
            }
            m.Result = IntPtr.Zero;
            return;
        }
        if ((m.Msg == WM_PRINT || m.Msg == WM_PRINTCLIENT) && DropDownStyle == ComboBoxStyle.DropDownList)
        {
            using (var g = Graphics.FromHdc(m.WParam))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PaintField(g, ClientRectangle, DeviceDpi / 96f);
            }
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_CTLCOLORLISTBOX)
        {
            if (_listBrush == IntPtr.Zero)
            {
                Color c = UiTheme.CardAlt;
                _listBrush = CreateSolidBrush(c.R | (c.G << 8) | (c.B << 16));
            }
            m.Result = _listBrush;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (_listBrush != IntPtr.Zero)
        {
            DeleteObject(_listBrush);
            _listBrush = IntPtr.Zero;
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        Invalidate();
    }

    protected override void OnDropDown(EventArgs e)
    {
        base.OnDropDown(e);
        Invalidate();
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        base.OnDropDownClosed(e);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    /// <summary>Dropdown list items: dark selection band with teal left bar; DrawItem handlers still run afterwards.</summary>
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index >= 0 && e.Index < Items.Count)
        {
            float s = DeviceDpi / 96f;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool enabled = (e.State & DrawItemState.Disabled) == DrawItemState.Disabled || !Enabled;
            Color back = selected ? UiTheme.Selection : UiTheme.CardAlt;
            Color fore = enabled ? UiTheme.Text : UiTheme.DisabledText;
            using (var b = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(b, e.Bounds);
            }
            if (selected)
            {
                using var accent = new SolidBrush(UiTheme.Accent);
                e.Graphics.FillRectangle(accent, new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(2, (int)(3f * s)), e.Bounds.Height));
            }
            string text = GetItemText(Items[e.Index]);
            var textRect = new Rectangle(e.Bounds.X + (int)(10f * s), e.Bounds.Y, Math.Max(0, e.Bounds.Width - (int)(16f * s)), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, Font, textRect, fore, back,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        base.OnDrawItem(e);
    }

    private void PaintField(Graphics g, Rectangle bounds, float s)
    {
        if (bounds.Width < 8 || bounds.Height < 8) return;
        bool enabled = Enabled;
        bool focused = Focused;
        bool open = DroppedDown;

        Color fill = !enabled ? UiTheme.DisabledSurface
            : open ? UiTheme.ButtonDown
            : _hover ? UiTheme.ButtonHover
            : UiTheme.ButtonBack;
        Color border = !enabled ? UiTheme.DisabledBorder
            : _hover || open ? UiTheme.ControlHoverBorder
            : UiTheme.ButtonBorder;
        Color fore = !enabled ? UiTheme.DisabledText : UiTheme.Text;
        Color arrow = !enabled ? UiTheme.DisabledText : open ? UiTheme.Accent : UiTheme.Text;

        using (var clear = new SolidBrush(UiTheme.CardBack))
        {
            g.FillRectangle(clear, bounds);
        }

        float inset = 1f * s;
        var body = new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2f, bounds.Height - inset * 2f);
        if (body.Width < 4f || body.Height < 4f) return;
        float radius = 6f * s;
        UiSurface.DrawGlass(g, body, fill, border, radius, s, true, open ? 2f : 3f);

        // Selected text (flat semantic fill behind it, so contrast is the token ratio).
        string text = SelectedIndex >= 0 ? GetItemText(SelectedItem) : Text;
        var textRect = new Rectangle(
            (int)(body.X + 10f * s),
            (int)body.Y,
            (int)Math.Max(0f, body.Width - 36f * s),
            (int)body.Height);
        TextRenderer.DrawText(g, text ?? "", Font, textRect, fore, fill,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Chevron: points down at rest, flips up and turns teal while the list is open.
        float dir = open ? -1f : 1f;
        float cx = body.Right - 13f * s;
        float cy = body.Y + body.Height / 2f;
        float dx = 4.5f * s;
        float dy = 2.5f * s;
        using (var pen = new Pen(arrow, Math.Max(1.6f, 1.8f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLines(pen, new[]
            {
                new PointF(cx - dx, cy - dy * dir),
                new PointF(cx, cy + dy * dir),
                new PointF(cx + dx, cy - dy * dir)
            });
        }

        // Focus: 2 DIP white ring on the field edge (same FocusRing token as UiButton/UiCheckBox).
        if (focused)
        {
            var ring = new RectangleF(body.X + 1f * s, body.Y + 1f * s, body.Width - 2f * s, body.Height - 2f * s);
            using var pen = new Pen(UiTheme.FocusRing, Math.Max(2f, 2f * s));
            using var path = UiPalette.RoundedRect(ring, Math.Max(1f, radius - 1f * s));
            g.DrawPath(pen, path);
        }
    }
}
