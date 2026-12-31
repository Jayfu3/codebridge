using System.Drawing.Drawing2D;

namespace CodeBridge.App;

internal static class Ui
{
    public const string MonoFamily = "Consolas";
    private static readonly HashSet<string> InstalledFamilies = LoadInstalledFamilies();

    // Noto Sans SC has real Light / Regular / Medium / SemiBold families on
    // Windows 11 and looks much more contemporary than synthetic bold YaHei.
    // Fall back to Microsoft YaHei UI on machines where it is not installed.
    public static readonly string Family = ResolveFamily("Noto Sans SC", "Microsoft YaHei UI", "Segoe UI");
    private static readonly string SemiboldFamily = ResolveFamily(
        "Noto Sans SC SemiBold", "Noto Sans SC Medium", "Microsoft YaHei UI", "Segoe UI");
    private static readonly string LightFamily = ResolveFamily(
        "Noto Sans SC Light", "Noto Sans SC", "Microsoft YaHei UI Light", "Segoe UI");

    public static readonly Color Page = Hex("#F2F5FA");
    public static readonly Color White = Color.White;
    public static readonly Color CardBorder = Hex("#E4E9F2");
    public static readonly Color Text = Hex("#101828");
    public static readonly Color TextSoft = Hex("#344054");
    public static readonly Color Muted = Hex("#667085");
    public static readonly Color Faint = Hex("#98A2B3");
    public static readonly Color Accent = Hex("#2563EB");
    public static readonly Color AccentDark = Hex("#1D4ED8");
    public static readonly Color AccentPressed = Hex("#1E40AF");
    public static readonly Color AccentSoft = Hex("#EEF4FF");
    public static readonly Color AccentSoftHover = Hex("#E0EAFF");
    public static readonly Color AccentSoftPressed = Hex("#D1DEFF");
    public static readonly Color HeaderTop = Hex("#0B1637");
    public static readonly Color HeaderMid = Hex("#17337A");
    public static readonly Color HeaderBottom = Hex("#275FD4");
    public static readonly Color Green = Hex("#067647");
    public static readonly Color GreenBright = Hex("#34D399");
    public static readonly Color GreenSoft = Hex("#ECFDF3");
    public static readonly Color Yellow = Hex("#F59E0B");
    public static readonly Color Field = Hex("#F6F8FC");
    public static readonly Color FieldBorder = Hex("#E8EDF6");
    public static readonly Color Red = Hex("#D92D20");
    public static readonly Color RedSoft = Hex("#FEE4E2");
    public static readonly Color AmberSoft = Hex("#FFF6E5");
    public static readonly Color AmberText = Hex("#93520B");

    private static HashSet<string> LoadInstalledFamilies()
    {
        using var fonts = new System.Drawing.Text.InstalledFontCollection();
        return new HashSet<string>(
            fonts.Families.Select(family => family.Name),
            StringComparer.OrdinalIgnoreCase);
    }

    private static string ResolveFamily(params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (InstalledFamilies.Contains(candidate))
            {
                return candidate;
            }
        }

        return candidates[^1];
    }

    public static Color Hex(string value) => ColorTranslator.FromHtml(value);

    public static float Scale(Control control) => control.DeviceDpi / 96f;

    public static int Px(Control control, float value) => (int)Math.Round(value * Scale(control));

    public static float F(Control control, float value) => value * Scale(control);

    public static Font Font(float size, FontStyle style = FontStyle.Regular)
    {
        var family = (style & FontStyle.Bold) != 0 ? SemiboldFamily : Family;
        return new Font(family, size, FontStyle.Regular, GraphicsUnit.Point);
    }

    public static Font Light(float size) =>
        new(LightFamily, size, FontStyle.Regular, GraphicsUnit.Point);

    public static Font Mono(float size, FontStyle style = FontStyle.Regular) =>
        new(MonoFamily, size, style, GraphicsUnit.Point);

    public static GraphicsPath Round(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(Math.Min(rect.Width, rect.Height), radius * 2f);
        if (diameter <= 0.1f)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = new RectangleF(rect.X, rect.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRound(Graphics graphics, Color color, RectangleF rect, float radius)
    {
        using var path = Round(rect, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }

    public static void DrawRound(Graphics graphics, Color color, float width, RectangleF rect, float radius)
    {
        using var path = Round(rect, radius);
        using var pen = new Pen(color, width);
        graphics.DrawPath(pen, path);
    }
}

internal enum ButtonGlyph
{
    None,
    Copy,
    Check,
    Swap,
    Refresh,
    Book,
    Qr,
    Phone,
}

/// <summary>
/// A fully custom button control. It deliberately does not derive from the
/// native Button class: the native control keeps painting a 1px flat border on
/// its left edge even with UserPaint, which showed up as an unwanted line.
/// </summary>
internal sealed class RoundedButton : Control
{
    private bool _hover;
    private bool _pressed;

    public Color SurfaceColor { get; set; } = Ui.White;
    public Color FillColor { get; set; } = Ui.Accent;
    public Color HoverColor { get; set; } = Ui.AccentDark;
    public Color PressedColor { get; set; } = Ui.AccentDark;
    public Color TextColor { get; set; } = Ui.White;
    public Color DisabledFill { get; set; } = Ui.Hex("#E2E8F0");
    public Color DisabledText { get; set; } = Ui.Hex("#94A3B8");
    public Color? BorderColor { get; set; }
    public float CornerRadius { get; set; } = 9f;
    public float BorderWidth { get; set; } = 1f;
    public ButtonGlyph Glyph { get; set; } = ButtonGlyph.None;

    public RoundedButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        BackColor = Ui.White;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left && Enabled)
        {
            Focus();
            _pressed = true;
            Invalidate();
        }

        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = false;
            Invalidate();
        }

        // The base Control class raises Click for a mouse release inside its
        // bounds (StandardClick). Do not call OnClick here as well.
        base.OnMouseUp(mevent);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = true;
            Invalidate();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = false;
            Invalidate();
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        base.OnKeyUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled)
        {
            _hover = false;
            _pressed = false;
        }

        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        var fill = !Enabled
            ? DisabledFill
            : _pressed
                ? PressedColor
                : _hover
                    ? HoverColor
                    : FillColor;

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var radius = Ui.F(this, CornerRadius);
        using (var path = Ui.Round(rect, radius))
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
        }

        if (BorderColor is { } border)
        {
            using var path = Ui.Round(rect, radius);
            using var pen = new Pen(border, Ui.F(this, BorderWidth));
            g.DrawPath(pen, path);
        }

        if (Focused && ShowFocusCues)
        {
            using var path = Ui.Round(new RectangleF(1.5f, 1.5f, Width - 3f, Height - 3f), Math.Max(2, radius - 1.5f));
            using var pen = new Pen(Color.FromArgb(130, TextColor), Ui.F(this, 1.5f));
            g.DrawPath(pen, path);
        }

        var foreground = Enabled ? TextColor : DisabledText;
        var textFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        if (Glyph == ButtonGlyph.None)
        {
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                ClientRectangle,
                foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        else
        {
            var iconSize = Ui.F(this, 14f);
            var gap = Ui.F(this, 6f);
            var size = TextRenderer.MeasureText(g, Text, Font, new Size(10000, 100), textFlags);
            var totalWidth = iconSize + gap + size.Width;
            var startX = Math.Max(Ui.F(this, 4f), (Width - totalWidth) / 2f);
            var iconRect = new RectangleF(startX, (Height - iconSize) / 2f, iconSize, iconSize);
            DrawGlyph(g, Glyph, iconRect, foreground, fill);
            var textRect = new Rectangle(
                (int)(startX + iconSize + gap),
                0,
                Math.Max(1, (int)(size.Width + Ui.F(this, 2f))),
                Height);
            TextRenderer.DrawText(g, Text, Font, textRect, foreground, textFlags | TextFormatFlags.Left);
        }
    }

    private static void DrawGlyph(Graphics g, ButtonGlyph glyph, RectangleF rect, Color color, Color fill)
    {
        var unit = rect.Width / 14f;
        using var pen = new Pen(color, Math.Max(1.25f, unit * 1.35f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        var x = rect.X;
        var y = rect.Y;

        switch (glyph)
        {
            case ButtonGlyph.Copy:
            {
                using var back = Ui.Round(new RectangleF(x + 0.8f * unit, y + 0.8f * unit, 8.3f * unit, 8.3f * unit), 1.8f * unit);
                g.DrawPath(pen, back);
                var front = new RectangleF(x + 4.6f * unit, y + 4.6f * unit, 8.4f * unit, 8.4f * unit);
                using var frontPath = Ui.Round(front, 1.8f * unit);
                using var mask = new SolidBrush(fill);
                g.FillPath(mask, frontPath);
                g.DrawPath(pen, frontPath);
                break;
            }
            case ButtonGlyph.Check:
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 2.4f * unit, y + 7.2f * unit),
                    new PointF(x + 5.7f * unit, y + 10.4f * unit),
                    new PointF(x + 11.7f * unit, y + 3.5f * unit),
                });
                break;
            }
            case ButtonGlyph.Swap:
            {
                g.DrawLine(pen, x + 2f * unit, y + 4.4f * unit, x + 12f * unit, y + 4.4f * unit);
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 5.2f * unit, y + 1.4f * unit),
                    new PointF(x + 1.9f * unit, y + 4.4f * unit),
                    new PointF(x + 5.2f * unit, y + 7.4f * unit),
                });
                g.DrawLine(pen, x + 12f * unit, y + 9.6f * unit, x + 2f * unit, y + 9.6f * unit);
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 8.8f * unit, y + 6.6f * unit),
                    new PointF(x + 12.1f * unit, y + 9.6f * unit),
                    new PointF(x + 8.8f * unit, y + 12.6f * unit),
                });
                break;
            }
            case ButtonGlyph.Refresh:
            {
                var arc = new RectangleF(x + 1.7f * unit, y + 1.7f * unit, 10.6f * unit, 10.6f * unit);
                g.DrawArc(pen, arc, -55f, 295f);
                var endX = x + 1.7f * unit + 10.6f * unit * 0.5f + 5.3f * unit * (float)Math.Cos(240 * Math.PI / 180);
                var endY = y + 1.7f * unit + 10.6f * unit * 0.5f + 5.3f * unit * (float)Math.Sin(240 * Math.PI / 180);
                g.DrawLines(pen, new[]
                {
                    new PointF(endX - 3.6f * unit, endY - 0.2f * unit),
                    new PointF(endX, endY),
                    new PointF(endX - 0.2f * unit, endY + 3.6f * unit),
                });
                break;
            }
            case ButtonGlyph.Book:
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 7f * unit, y + 3.4f * unit),
                    new PointF(x + 2.2f * unit, y + 2.1f * unit),
                    new PointF(x + 2.2f * unit, y + 9.3f * unit),
                    new PointF(x + 7f * unit, y + 11.3f * unit),
                    new PointF(x + 11.8f * unit, y + 9.3f * unit),
                    new PointF(x + 11.8f * unit, y + 2.1f * unit),
                    new PointF(x + 7f * unit, y + 3.4f * unit),
                });
                g.DrawLine(pen, x + 7f * unit, y + 3.4f * unit, x + 7f * unit, y + 11.3f * unit);
                break;
            }
            case ButtonGlyph.Qr:
            {
                var finder = 4.4f * unit;
                foreach (var (fx, fy) in new[] { (1.0f, 1.0f), (8.6f, 1.0f), (1.0f, 8.6f) })
                {
                    using var box = Ui.Round(new RectangleF(x + fx * unit, y + fy * unit, finder, finder), 1f * unit);
                    g.DrawPath(pen, box);
                }

                using var dot = new SolidBrush(color);
                var dotSize = 1.5f * unit;
                foreach (var (dx, dy) in new[] { (8.6f, 8.6f), (10.9f, 8.6f), (8.6f, 10.9f), (11.1f, 11.1f), (13.0f, 10.8f) })
                {
                    g.FillRectangle(dot, x + dx * unit, y + dy * unit, dotSize, dotSize);
                }

                break;
            }
            case ButtonGlyph.Phone:
            {
                using var body = Ui.Round(new RectangleF(x + 3.1f * unit, y + 0.9f * unit, 7.8f * unit, 12.2f * unit), 1.9f * unit);
                g.DrawPath(pen, body);
                g.DrawLine(pen, x + 5.6f * unit, y + 10.6f * unit, x + 8.4f * unit, y + 10.6f * unit);
                break;
            }
        }
    }
}

/// <summary>White rounded card that exposes one flat surface color to its children.</summary>
internal sealed class CardPanel : Panel
{
    public float CornerRadius { get; set; } = 18f;
    public Color SurfaceColor { get; set; } = Ui.White;
    public Color BorderColor { get; set; } = Ui.CardBorder;

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Page;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.Page);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var radius = Ui.F(this, CornerRadius);
        using (var path = Ui.Round(rect, radius))
        using (var brush = new SolidBrush(SurfaceColor))
        {
            g.FillPath(brush, path);
        }
    }
}

/// <summary>Read-only rounded value field used for the URL and the pairing token.</summary>
internal sealed class ValueField : Control
{
    private readonly Font _font;
    private readonly Font _placeholderFont;

    public string Value { get; set; } = string.Empty;
    public bool IsPlaceholder { get; set; }
    public Color SurfaceColor { get; set; } = Ui.White;
    public Color FillColor { get; set; } = Ui.Field;
    public Color BorderColor { get; set; } = Ui.FieldBorder;
    public float CornerRadius { get; set; } = 10f;

    public ValueField()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _font = Ui.Mono(9.2f);
        _placeholderFont = Ui.Font(8.9f);
        BackColor = Ui.White;
        TabStop = false;
    }

    public void SetValue(string value, bool placeholder = false)
    {
        Value = value;
        IsPlaceholder = placeholder;
        AccessibleName = value;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var radius = Ui.F(this, CornerRadius);
        using (var path = Ui.Round(rect, radius))
        using (var brush = new SolidBrush(FillColor))
        {
            g.FillPath(brush, path);
        }

        var textRect = new Rectangle(
            Ui.Px(this, 13),
            Ui.Px(this, 1),
            Math.Max(1, Width - Ui.Px(this, 22)),
            Height - Ui.Px(this, 2));
        TextRenderer.DrawText(
            g,
            Value,
            IsPlaceholder ? _placeholderFont : _font,
            textRect,
            IsPlaceholder ? Ui.Muted : Ui.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _placeholderFont.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>A numbered instruction row for the setup card.</summary>
internal sealed class StepItem : Control
{
    private readonly Font _mainFont;
    private readonly Font _detailFont;
    private readonly Font _numberFont;

    public int Number { get; set; }
    public string MainText { get; set; } = string.Empty;
    public string DetailText { get; set; } = string.Empty;
    public Color SurfaceColor { get; set; } = Ui.White;

    public StepItem()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _mainFont = Ui.Font(9.2f);
        _detailFont = Ui.Font(8.0f);
        _numberFont = Ui.Font(7.7f, FontStyle.Bold);
        BackColor = Ui.White;
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        var badgeSize = Ui.F(this, 20f);
        var badgeRect = new RectangleF(Ui.F(this, 0f), Ui.F(this, 2f), badgeSize, badgeSize);
        using (var path = Ui.Round(badgeRect, Ui.F(this, 6.5f)))
        using (var brush = new SolidBrush(Ui.AccentSoft))
        {
            g.FillPath(brush, path);
        }

        TextRenderer.DrawText(
            g,
            Number.ToString(),
            _numberFont,
            Rectangle.Round(badgeRect),
            Ui.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        var textLeft = Ui.Px(this, 29f);
        var textWidth = Math.Max(1, Width - textLeft);
        TextRenderer.DrawText(
            g,
            MainText,
            _mainFont,
            new Rectangle(textLeft, Ui.Px(this, 0f), textWidth, Ui.Px(this, 19f)),
            Ui.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(
            g,
            DetailText,
            _detailFont,
            new Rectangle(textLeft, Ui.Px(this, 17f), textWidth, Ui.Px(this, 17f)),
            Ui.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mainFont.Dispose();
            _detailFont.Dispose();
            _numberFont.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Empty history area: six quiet slots waiting for the next code.</summary>
internal sealed class EmptyState : Control
{
    private readonly Font _mainFont;
    private readonly Font _subFont;

    public string MainText { get; set; } = "等待 iPhone 发来验证码";
    public string SubText { get; set; } = "收到后将自动复制到剪贴板";
    public Color SurfaceColor { get; set; } = Ui.White;

    public EmptyState()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _mainFont = Ui.Font(9.4f, FontStyle.Bold);
        _subFont = Ui.Font(8.2f);
        BackColor = Ui.White;
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        const int slotCount = 6;
        var slotWidth = Ui.F(this, 26f);
        var slotHeight = Ui.F(this, 34f);
        var gap = Ui.F(this, 7f);
        var totalWidth = slotCount * slotWidth + (slotCount - 1) * gap;
        var contentHeight = slotHeight + Ui.F(this, 17f) + Ui.F(this, 20f) + Ui.F(this, 18f);
        var startX = (Width - totalWidth) / 2f;
        var startY = Math.Max(Ui.F(this, 4f), (Height - contentHeight) / 2f);

        for (var i = 0; i < slotCount; i++)
        {
            var slot = new RectangleF(startX + i * (slotWidth + gap), startY, slotWidth, slotHeight);
            using (var path = Ui.Round(slot, Ui.F(this, 7f)))
            using (var brush = new SolidBrush(Ui.Hex("#F5F8FD")))
            {
                g.FillPath(brush, path);
            }

            using var dot = new SolidBrush(Ui.Hex("#CBD5E1"));
            var dotSize = Ui.F(this, 4f);
            g.FillEllipse(dot, slot.X + (slot.Width - dotSize) / 2f, slot.Y + (slot.Height - dotSize) / 2f, dotSize, dotSize);
        }

        var mainTop = startY + slotHeight + Ui.F(this, 17f);
        TextRenderer.DrawText(
            g,
            MainText,
            _mainFont,
            new Rectangle(Ui.Px(this, 12f), (int)mainTop, Math.Max(1, Width - Ui.Px(this, 24f)), Ui.Px(this, 20f)),
            Ui.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(
            g,
            SubText,
            _subFont,
            new Rectangle(
                Ui.Px(this, 12f),
                (int)(mainTop + Ui.F(this, 20f)),
                Math.Max(1, Width - Ui.Px(this, 24f)),
                Ui.Px(this, 18f)),
            Ui.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mainFont.Dispose();
            _subFont.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>One recent code. Click anywhere (or press Enter/Space) to copy it.</summary>
internal sealed class HistoryRow : Control
{
    private readonly Font _codeFont;
    private readonly Font _metaFont;
    private readonly Font _timeFont;
    private readonly Font _buttonFont;
    private readonly System.Windows.Forms.Timer _feedbackTimer;
    private bool _hover;
    private DateTime _copiedUntil = DateTime.MinValue;

    public string Code { get; set; } = string.Empty;
    public string Sender { get; set; } = string.Empty;
    public string TimeText { get; set; } = string.Empty;
    public Color SurfaceColor { get; set; } = Ui.White;
    public bool ShowDivider { get; set; }
    public event Action<string>? CopyRequested;

    public HistoryRow()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _codeFont = Ui.Mono(14f, FontStyle.Bold);
        _metaFont = Ui.Font(8.7f);
        _timeFont = Ui.Font(8.0f);
        _buttonFont = Ui.Font(8.4f, FontStyle.Bold);
        _feedbackTimer = new System.Windows.Forms.Timer { Interval = 1300 };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            Invalidate();
        };
        BackColor = Ui.White;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            RequestCopy();
        }

        base.OnMouseClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            RequestCopy();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    private void RequestCopy()
    {
        CopyRequested?.Invoke(Code);
        _copiedUntil = DateTime.UtcNow.AddMilliseconds(1300);
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        var rowRect = new RectangleF(0f, 0f, Width - 1f, Height - 1f);
        if (_hover)
        {
            using var path = Ui.Round(rowRect, Ui.F(this, 9f));
            using var brush = new SolidBrush(Ui.Hex("#F7FAFF"));
            g.FillPath(brush, path);
        }

        if (Focused && ShowFocusCues)
        {
            using var path = Ui.Round(new RectangleF(1f, 1f, Width - 3f, Height - 3f), Ui.F(this, 8f));
            using var pen = new Pen(Color.FromArgb(110, Ui.Accent), 1.2f);
            g.DrawPath(pen, path);
        }

        var codeRect = new Rectangle(Ui.Px(this, 12f), 0, Ui.Px(this, 112f), Height);
        TextRenderer.DrawText(
            g,
            Code,
            _codeFont,
            codeRect,
            Ui.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        var buttonWidth = Ui.Px(this, 66f);
        var buttonHeight = Ui.Px(this, 26f);
        var buttonRect = new Rectangle(Width - buttonWidth - Ui.Px(this, 8f), (Height - buttonHeight) / 2, buttonWidth, buttonHeight);
        var copied = DateTime.UtcNow < _copiedUntil;
        var pillColor = copied ? Ui.GreenSoft : _hover ? Ui.AccentSoftHover : Ui.AccentSoft;
        var pillRect = new RectangleF(buttonRect.X + 0.5f, buttonRect.Y + 0.5f, buttonRect.Width - 1f, buttonRect.Height - 1f);
        using (var path = Ui.Round(pillRect, Ui.F(this, 10f)))
        using (var brush = new SolidBrush(pillColor))
        {
            g.FillPath(brush, path);
        }

        var pillText = copied ? "已复制" : "复制";
        var pillTextColor = copied ? Ui.Green : Ui.Accent;
        var pillFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        var pillMeasure = TextRenderer.MeasureText(g, pillText, _buttonFont, new Size(1000, 100), pillFlags);
        var iconSize = Ui.F(this, 11f);
        var iconGap = Ui.F(this, 4f);
        var groupWidth = iconSize + iconGap + pillMeasure.Width;
        var groupX = buttonRect.X + (buttonRect.Width - groupWidth) / 2f;
        var glyphRect = new RectangleF(groupX, buttonRect.Y + (buttonRect.Height - iconSize) / 2f, iconSize, iconSize);
        DrawPillGlyph(g, copied, glyphRect, pillTextColor, pillColor);
        TextRenderer.DrawText(
            g,
            pillText,
            _buttonFont,
            new Rectangle(
                (int)(groupX + iconSize + iconGap),
                buttonRect.Y,
                Math.Max(1, pillMeasure.Width + 2),
                buttonRect.Height),
            pillTextColor,
            pillFlags | TextFormatFlags.Left);

        var metaLeft = Ui.Px(this, 132f);
        var metaWidth = Math.Max(1, buttonRect.X - metaLeft - Ui.Px(this, 8f));
        TextRenderer.DrawText(
            g,
            Sender,
            _metaFont,
            new Rectangle(metaLeft, Ui.Px(this, 4f), metaWidth, Ui.Px(this, 18f)),
            Ui.TextSoft,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(
            g,
            TimeText,
            _timeFont,
            new Rectangle(metaLeft, Ui.Px(this, 21f), metaWidth, Ui.Px(this, 16f)),
            Ui.Faint,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    private static void DrawPillGlyph(Graphics g, bool check, RectangleF rect, Color color, Color fill)
    {
        var unit = rect.Width / 11f;
        using var pen = new Pen(color, Math.Max(1.1f, unit * 1.32f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        if (check)
        {
            g.DrawLines(pen, new[]
            {
                new PointF(rect.X + 2f * unit, rect.Y + 5.6f * unit),
                new PointF(rect.X + 4.5f * unit, rect.Y + 8.1f * unit),
                new PointF(rect.X + 9.2f * unit, rect.Y + 3.1f * unit),
            });
            return;
        }

        using (var back = Ui.Round(new RectangleF(rect.X + 0.5f * unit, rect.Y + 1.4f * unit, 7.1f * unit, 7.1f * unit), 1.4f * unit))
        {
            g.DrawPath(pen, back);
        }

        var frontRect = new RectangleF(rect.X + 3.0f * unit, rect.Y + 3.0f * unit, 7.1f * unit, 7.1f * unit);
        using var front = Ui.Round(frontRect, 1.4f * unit);
        using var mask = new SolidBrush(fill);
        g.FillPath(mask, front);
        g.DrawPath(pen, front);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _feedbackTimer.Dispose();
            _codeFont.Dispose();
            _metaFont.Dispose();
            _timeFont.Dispose();
            _buttonFont.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>A small custom checkbox: rounded square, drawn check mark, no native chrome.</summary>
internal sealed class ToggleCheck : Control
{
    private readonly Font _font;
    private bool _checked;
    private bool _hover;

    public string Label { get; set; } = string.Empty;
    public Color SurfaceColor { get; set; } = Ui.Page;
    public Color TextColor { get; set; } = Ui.Muted;
    public Color AccentColor { get; set; } = Ui.Accent;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
            {
                return;
            }

            _checked = value;
            Invalidate();
        }
    }

    public event EventHandler? CheckedChanged;

    public ToggleCheck()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _font = Ui.Font(8.4f);
        BackColor = Ui.Page;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Toggle();
        }

        base.OnMouseClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space)
        {
            Toggle();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    private void Toggle()
    {
        _checked = !_checked;
        Invalidate();
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var surface = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(surface, ClientRectangle);
        }

        var box = Ui.F(this, 16f);
        var boxRect = new RectangleF(1f, (Height - box) / 2f, box, box);
        using (var path = Ui.Round(boxRect, Ui.F(this, 4.5f)))
        {
            if (_checked)
            {
                using var fill = new SolidBrush(AccentColor);
                g.FillPath(fill, path);
            }
            else
            {
                using var fill = new SolidBrush(_hover ? Ui.Hex("#F9FBFF") : Ui.White);
                g.FillPath(fill, path);
                using var border = new Pen(_hover ? Color.FromArgb(180, AccentColor) : Ui.Hex("#98A2B3"), Ui.F(this, 1.2f));
                g.DrawPath(border, path);
            }
        }

        if (_checked)
        {
            using var check = new Pen(Ui.White, Math.Max(1.4f, Ui.F(this, 1.8f)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            var left = boxRect.Left + box * 0.24f;
            var right = boxRect.Left + box * 0.76f;
            var midX = boxRect.Left + box * 0.45f;
            var midY = boxRect.Top + box * 0.62f;
            g.DrawLines(check, new[]
            {
                new PointF(left, midY - box * 0.06f),
                new PointF(midX, boxRect.Top + box * 0.78f),
                new PointF(right, boxRect.Top + box * 0.26f),
            });
        }

        if (Focused && ShowFocusCues)
        {
            using var focusPath = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Ui.F(this, 6f));
            using var ring = new Pen(Color.FromArgb(100, AccentColor), 1.2f);
            g.DrawPath(ring, focusPath);
        }

        TextRenderer.DrawText(
            g,
            Label,
            _font,
            new Rectangle(Ui.Px(this, 26f), 0, Math.Max(1, Width - Ui.Px(this, 26f)), Height),
            TextColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
        }

        base.Dispose(disposing);
    }
}
