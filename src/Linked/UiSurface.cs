using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Linked;

/// <summary>Semantic glass surfaces for <see cref="UiGlassPanel"/> and <see cref="UiSurface.PaintHeader"/> etc.</summary>
internal enum UiGlassKind
{
    Page,
    Header,
    Footer,
    Card,
    Raised,
    Inset
}

/// <summary>
/// Direction A glass painting primitives shared by every control and by MainForm's own surfaces.
/// Base fills are always flat semantic tokens; translucency is limited to a top gloss band, a
/// 1 DIP inner highlight stroke and soft shadow layers, so measured text contrast is exact.
/// </summary>
internal static class UiSurface
{
    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color Lighten(Color c, int amount)
    {
        return Color.FromArgb(c.A, Math.Min(255, c.R + amount), Math.Min(255, c.G + amount), Math.Min(255, c.B + amount));
    }

    public static Color Darken(Color c, int amount)
    {
        return Color.FromArgb(c.A, Math.Max(0, c.R - amount), Math.Max(0, c.G - amount), Math.Max(0, c.B - amount));
    }

    /// <summary>Flat page backdrop (the page layer stays flat so cards never show a mismatched halo).</summary>
    public static void PaintPage(Graphics g, Rectangle bounds, float s = 1f)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var brush = new SolidBrush(UiTheme.PageBack);
        g.FillRectangle(brush, bounds);
    }

    /// <summary>Glass header bar: vertical gradient (HeaderTop→HeaderBack), translucent top gloss, 1 DIP inner top highlight, bottom separator.</summary>
    public static void PaintHeader(Graphics g, Rectangle bounds, float s = 1f)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using (var brush = new LinearGradientBrush(bounds, UiTheme.HeaderTop, UiTheme.HeaderBack, LinearGradientMode.Vertical))
            g.FillRectangle(brush, bounds);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        int band = Math.Min(bounds.Height, (int)Math.Round(10 * s));
        if (band > 1)
        {
            using var gloss = new LinearGradientBrush(new Rectangle(bounds.X, bounds.Y, bounds.Width, band), UiTheme.GlassGloss, Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
            g.FillRectangle(gloss, bounds.X, bounds.Y, bounds.Width, band);
        }
        using (var pen = new Pen(UiTheme.GlassStroke, 1f)) g.DrawLine(pen, bounds.X, bounds.Y, bounds.Right, bounds.Y);
        using (var pen = new Pen(Color.FromArgb(28, 255, 255, 255), 1f)) g.DrawLine(pen, bounds.X, bounds.Bottom - 2, bounds.Right, bounds.Bottom - 2);
        using (var pen = new Pen(UiTheme.Border, 1f)) g.DrawLine(pen, bounds.X, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        g.Restore(state);
    }

    /// <summary>Glass footer bar: vertical gradient (FooterTop→HeaderBack), subtle top gloss, top separator + soft highlight below it.</summary>
    public static void PaintFooter(Graphics g, Rectangle bounds, float s = 1f)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using (var brush = new LinearGradientBrush(bounds, UiTheme.FooterTop, UiTheme.HeaderBack, LinearGradientMode.Vertical))
            g.FillRectangle(brush, bounds);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        int band = Math.Min(bounds.Height, (int)Math.Round(10 * s));
        if (band > 1)
        {
            using var gloss = new LinearGradientBrush(new Rectangle(bounds.X, bounds.Y, bounds.Width, band), UiTheme.GlassGlossSoft, Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
            g.FillRectangle(gloss, bounds.X, bounds.Y, bounds.Width, band);
        }
        using (var pen = new Pen(UiTheme.Border, 1f)) g.DrawLine(pen, bounds.X, bounds.Y, bounds.Right, bounds.Y);
        using (var pen = new Pen(Color.FromArgb(24, 255, 255, 255), 1f)) g.DrawLine(pen, bounds.X, bounds.Y + 1, bounds.Right, bounds.Y + 1);
        g.Restore(state);
    }

    /// <summary>
    /// Glass rounded rectangle: flat semantic fill + translucent top gloss band + 1 DIP inner highlight
    /// + optional 1 DIP edge stroke. Text is expected to sit below the gloss band on the flat base.
    /// </summary>
    public static void DrawGlass(Graphics g, RectangleF r, Color surface, Color edge, float radius, float s, bool edgeVisible = true, float glossHeight = 12f)
    {
        if (r.Width <= 1f || r.Height <= 1f) return;
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        try
        {
            using (var path = UiPalette.RoundedRect(r, radius))
            {
                using (var fill = new SolidBrush(surface)) g.FillPath(fill, path);
                var state = g.Save();
                g.SetClip(path);
                float band = Math.Min(Math.Max(0f, glossHeight) * s, r.Height * 0.45f);
                if (band > 0.5f)
                {
                    using var gloss = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y, Math.Max(1f, r.Width), band),
                        UiTheme.GlassGloss, Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
                    g.FillRectangle(gloss, r.X, r.Y, r.Width, band);
                }
                float inset = Math.Max(1f, 1.2f * s);
                float from = r.X + Math.Min(radius + 2f * s, r.Width / 2f);
                float to = r.Right - Math.Min(radius + 2f * s, r.Width / 2f);
                if (to > from)
                {
                    using var pen = new Pen(UiTheme.GlassStroke, Math.Max(1f, s));
                    g.DrawLine(pen, from, r.Y + inset, to, r.Y + inset);
                }
                g.Restore(state);
                if (edgeVisible && edge.A > 0)
                {
                    var er = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                    using var pen = new Pen(edge, Math.Max(1f, s));
                    using var edgePath = UiPalette.RoundedRect(er, Math.Max(0f, radius - 0.5f));
                    g.DrawPath(pen, edgePath);
                }
            }
        }
        finally
        {
            g.SmoothingMode = oldMode;
        }
    }

    /// <summary>Soft two-layer drop shadow under a card body (drawn before the glass body on top).</summary>
    public static void DrawSoftShadow(Graphics g, RectangleF body, float radius, float s, int depth = 4)
    {
        if (depth <= 0 || body.Width <= 1f || body.Height <= 1f) return;
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        try
        {
            for (int i = depth; i >= 1; i -= 2)
            {
                var rr = new RectangleF(body.X - i * 0.2f * s, body.Y + i * 0.55f * s, body.Width + i * 0.4f * s, body.Height + i * 0.15f * s);
                using var brush = new SolidBrush(i > 2 ? UiTheme.GlassShadowSoft : UiTheme.GlassShadow);
                using var path = UiPalette.RoundedRect(rr, radius + i * 0.4f * s);
                g.FillPath(brush, path);
            }
        }
        finally
        {
            g.SmoothingMode = old;
        }
    }
}

/// <summary>
/// Ready-to-use glass container for MainForm's page/header/footer/card bands. Header and footer kinds
/// paint the same gradient + gloss as <see cref="UiSurface.PaintHeader"/> / <see cref="UiSurface.PaintFooter"/>.
/// </summary>
internal sealed class UiGlassPanel : Panel
{
    private UiGlassKind _kind = UiGlassKind.Card;
    private Color _edgeColor = UiTheme.Border;
    private float _cornerRadius = 8f;
    private bool _elevated = true;
    private bool _drawEdge = true;

    public UiGlassKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            ApplyKind();
            Invalidate();
        }
    }

    public Color EdgeColor
    {
        get => _edgeColor;
        set { if (_edgeColor != value) { _edgeColor = value; Invalidate(); } }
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

    public bool DrawEdge
    {
        get => _drawEdge;
        set { if (_drawEdge != value) { _drawEdge = value; Invalidate(); } }
    }

    public UiGlassPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ApplyKind();
    }

    public void SetKind(UiGlassKind kind) => Kind = kind;

    private void ApplyKind()
    {
        BackColor = _kind switch
        {
            UiGlassKind.Page => UiTheme.PageBack,
            UiGlassKind.Header => UiTheme.HeaderBack,
            UiGlassKind.Footer => UiTheme.HeaderBack,
            UiGlassKind.Raised => UiTheme.CardAlt,
            UiGlassKind.Inset => UiTheme.InsetSurface,
            _ => UiTheme.CardBack
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        switch (_kind)
        {
            case UiGlassKind.Page:
                UiSurface.PaintPage(g, ClientRectangle, s);
                return;
            case UiGlassKind.Header:
                UiSurface.PaintHeader(g, ClientRectangle, s);
                return;
            case UiGlassKind.Footer:
                UiSurface.PaintFooter(g, ClientRectangle, s);
                return;
        }
        g.Clear(Parent?.BackColor ?? UiTheme.PageBack);
        Color surface = _kind switch
        {
            UiGlassKind.Raised => UiTheme.CardAlt,
            UiGlassKind.Inset => UiTheme.InsetSurface,
            _ => BackColor
        };
        int shadow = _elevated && _kind == UiGlassKind.Card ? (int)Math.Round(4f * s) : 0;
        var body = new RectangleF(1f, 1f, Width - 3f, Height - 3f - shadow);
        if (body.Width <= 2f || body.Height <= 2f) return;
        if (shadow > 0) UiSurface.DrawSoftShadow(g, body, _cornerRadius * s, s, 4);
        UiSurface.DrawGlass(g, body, surface, _edgeColor, _cornerRadius * s, s, _drawEdge, 10f);
    }
}
