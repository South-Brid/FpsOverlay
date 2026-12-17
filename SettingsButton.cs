using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FpsOverlay;

enum ButtonKind { Nav, Style, Theme, Color, Follow, Toggle, Reset, Normal, Plain, Hotkey, DockKey, Check }

/// <summary>复用 WinForms 按钮的焦点、键盘和点击处理，按逻辑像素绘制设置页的交互控件。</summary>
sealed class SettingsButton : Button
{
    static readonly Color Blue = Renderer.Hex("#6DC6FF"), Ink = Renderer.Hex("#0E1C2A"),
        Surface = Renderer.Hex("#1B2028"), Edge = Renderer.Hex("#303742"), Label = Renderer.Hex("#D4DBE6"),
        Muted = Renderer.Hex("#ADB7C7"), Faint = Renderer.Hex("#8290A4"), SelectedBg = Renderer.Hex("#172C3D"),
        HoverBg = Renderer.Hex("#242B35"), HoverEdge = Renderer.Hex("#445266");

    public ButtonKind Kind { get; }
    public int Index { get; }
    bool _selected, _hover, _down;
    Color _swatch;
    float _scale = 1f;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float UiScale
    {
        get => _scale;
        set { if (_scale != value && value > 0) { _scale = value; Invalidate(); } }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            _selected = value;
            Invalidate();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Swatch
    {
        get => _swatch;
        set { if (_swatch != value) { _swatch = value; Invalidate(); } }
    }

    public SettingsButton(ButtonKind kind, string text, int index = 0)
    {
        Kind = kind;
        Index = index;
        Text = text;
        UseMnemonic = false;
        UseVisualStyleBackColor = false;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        AccessibleRole = kind switch
        {
            ButtonKind.Toggle or ButtonKind.Check => AccessibleRole.CheckButton,
            ButtonKind.Style or ButtonKind.Theme or ButtonKind.Color or ButtonKind.Follow => AccessibleRole.RadioButton,
            _ => AccessibleRole.PushButton
        };
    }

    sealed class ButtonInfo : ButtonBaseAccessibleObject
    {
        readonly SettingsButton button;
        public ButtonInfo(SettingsButton owner) : base(owner) => button = owner;

        public override AccessibleStates State => base.State | (!button.Selected ? AccessibleStates.None :
            button.AccessibleRole == AccessibleRole.PushButton ? AccessibleStates.Pressed : AccessibleStates.Checked);
        public override void DoDefaultAction() => button.PerformClick();
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new ButtonInfo(this);
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { _down = false; Invalidate(); base.OnMouseCaptureChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var state = g.Save();
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(UiScale, UiScale);
        float w = Width / UiScale, h = Height / UiScale;
        if (w >= 6 && h >= 6)
        {
            PaintContent(g, w, h);
            if (!Enabled || (_down && _hover))
            {
                using var tint = new SolidBrush(Color.FromArgb(Enabled ? 25 : 125, Enabled ? Color.Black : BackColor));
                g.FillRectangle(tint, 0, 0, w, h);
            }
            if (Focused && ShowFocusCues)
            {
                using var focus = new Pen(Color.White) { DashStyle = DashStyle.Dot };
                g.DrawRoundedRectangle(focus, new RectangleF(2, 2, w - 4, h - 4), new SizeF(4, 4));
            }
        }
        g.Restore(state);
    }

    void PaintContent(Graphics g, float w, float h)
    {
        float cx = w / 2, cy = h / 2;
        var bounds = new RectangleF(.65f, .65f, w - 1.3f, h - 1.3f);
        var fg = Selected ? Renderer.Hex("#8FD6FF") : _hover ? Color.White : Label;
        if (Kind is ButtonKind.Style or ButtonKind.Theme or ButtonKind.Follow or ButtonKind.Normal or ButtonKind.Reset or ButtonKind.Hotkey)
            Box(g, bounds, Kind == ButtonKind.Normal ? 5 : 8,
                Selected ? SelectedBg : _hover ? HoverBg : Surface, Selected ? Blue : _hover ? HoverEdge : Edge, Selected ? 1.4f : 1);
        switch (Kind)
        {
            case ButtonKind.Nav:
                if (Selected || _hover)
                    Box(g, bounds, 8, Selected ? Renderer.Hex("#203244") : HoverBg, Selected ? Renderer.Hex("#273E52") : Edge);
                var c = Selected ? Blue : _hover ? Color.White : Muted;
                float left = w >= 150 ? 18 : 12;
                NavIcon(g, left, cy - 10, c);
                Caption(g, Text, new(left + 34, 0, w - left - 34, h), 15, c, Selected, StringAlignment.Near);
                break;
            case ButtonKind.Style:
                float lh = h >= 95 ? 30 : 25;
                Thumbnail(g, w, h - lh - 5);
                Caption(g, Text, new(0, h - lh - 7, w, lh), 14, fg);
                if (Selected)
                {
                    float r = w >= 157 ? 8 : 6;
                    float x = w - r - 9, y = r + 9;
                    Dot(g, x, y, r, Blue);
                    Tick(g, x, y, Ink, r * .55f);
                }
                break;
            case ButtonKind.Theme:
                var t = Theme.Get(Index);
                float labelW = Math.Min(Text.Length * 14f + 1, w - 32);
                float x0 = (w - 30 - labelW) / 2;
                using (var sky = new SolidBrush(Renderer.Hex(t.Bg)))
                using (var accent = new SolidBrush(Renderer.Hex(t.Accent)))
                using (var rim = new Pen(Color.FromArgb(55, Color.White)))
                {
                    var circle = new RectangleF(x0, cy - 10, 20, 20);
                    g.FillEllipse(sky, circle);
                    g.FillPie(accent, circle.X, circle.Y, 20, 20, -45, 180);
                    g.DrawEllipse(rim, circle);
                }
                Caption(g, Text, new(x0 + 26, 0, labelW + 8, h), 14, fg);
                break;
            case ButtonKind.Color:
                float size = Math.Min(Math.Min(cx, cy) - 4, 11.5f);
                bool custom = Index == 4 && !Selected;
                if (!custom) Dot(g, cx, cy, size, Swatch);
                else
                {
                    using var plus = new Pen(Muted, 1.4f);
                    g.DrawLine(plus, cx - 4, cy, cx + 4, cy);
                    g.DrawLine(plus, cx, cy - 4, cx, cy + 4);
                }
                using (var p = new Pen(custom ? Faint : Color.FromArgb(50, Color.White)))
                {
                    if (custom) p.DashStyle = DashStyle.Dash;
                    g.DrawEllipse(p, cx - size, cy - size, size * 2, size * 2);
                    if (Selected || _hover)
                    {
                        p.DashStyle = DashStyle.Solid;
                        p.Width = 1.7f; p.Color = Selected ? Blue : Muted;
                        float outer = size + 3;
                        g.DrawEllipse(p, cx - outer, cy - outer, 2 * outer, 2 * outer);
                    }
                }
                break;
            case ButtonKind.Follow:
                if (Selected) Tick(g, cx - 28, cy, Blue, 4.5f);
                Caption(g, Text, new(Selected ? 19 : 0, 0, w - (Selected ? 19 : 0), h), 13, fg);
                break;
            case ButtonKind.Toggle:
                Box(g, new(cx - 18.5f, cy - 10.5f, 37, 21), 10.5f,
                    Selected ? (_hover ? Renderer.Hex("#9FDCFF") : Blue) : _hover ? Faint : HoverEdge);
                Dot(g, cx + (Selected ? 8 : -8), cy, 7.5f, Selected ? Ink : Color.White);
                break;
            case ButtonKind.Check:
                Box(g, new(1, cy - 8, 16, 16), 3, Selected ? Blue : Surface, Selected || _hover ? Blue : Faint);
                if (Selected) Tick(g, 9, cy, Ink, 5);
                Caption(g, Text, new(26, 0, w - 26, h), 14, _hover ? Color.White : Label, false, StringAlignment.Near);
                break;
            case ButtonKind.Reset:
                using (var pen = Stroke(fg, 1.35f))
                {
                    float x = cx - 30;
                    g.DrawArc(pen, x - 6, cy - 6, 12, 12, 202, 305);
                    g.DrawLines(pen, new PointF[] { new(x - 6, cy - 6), new(x - 6, cy - 1.5f), new(x - 2, cy - 1.5f) });
                }
                Caption(g, Text, new(22, 0, w - 22, h), 13, fg);
                break;
            case ButtonKind.Hotkey:
            case ButtonKind.DockKey:
                KeyCaps(g, w, h, fg);
                break;
            case ButtonKind.Plain:
                Caption(g, Text, bounds, 13, _hover ? Blue : Muted);
                break;
            default:
                Caption(g, Text, bounds, 13, fg);
                break;
        }
    }

    static Pen Stroke(Color color, float thickness) => new(color, thickness)
    {
        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
    };

    static void Box(Graphics g, RectangleF rect, float radius, Color color, Color edge = default, float thickness = 1)
    {
        var r = new SizeF(radius * 2, radius * 2);
        using var brush = new SolidBrush(color);
        g.FillRoundedRectangle(brush, rect, r);
        if (edge.IsEmpty) return;
        using var pen = new Pen(edge, thickness);
        g.DrawRoundedRectangle(pen, rect, r);
    }

    static void Dot(Graphics g, float x, float y, float radius, Color c)
    {
        using var brush = new SolidBrush(c);
        g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2);
    }

    static void Tick(Graphics g, float x, float y, Color c, float r)
    {
        using var check = Stroke(c, 1.9f);
        g.DrawLines(check, new PointF[] { new(x - r, y), new(x - r * .33f, y + r * .67f), new(x + r, y - r * .67f) });
    }

    static void Caption(Graphics g, string text, RectangleF rect, float px, Color color, bool bold = false,
        StringAlignment align = StringAlignment.Center, string family = "Microsoft YaHei UI")
    {
        using var font = new Font(family, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var fmt = StringFormat.GenericTypographic;
        fmt.FormatFlags = StringFormatFlags.NoWrap;
        fmt.Trimming = StringTrimming.EllipsisCharacter;
        fmt.Alignment = align;
        fmt.LineAlignment = StringAlignment.Center;
        g.DrawString(text, font, brush, rect, fmt);
    }

    void NavIcon(Graphics g, float x, float y, Color color)
    {
        var state = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(20f / 24, 20f / 24);
        using var p = Stroke(color, 1.8f);
        switch (Index)
        {
            case 0:
                using (var path = new GraphicsPath())
                {
                    path.AddArc(2, 2, 20, 20, 90, 267);
                    path.AddBezier(22, 11.5f, 22, 17, 12, 12, 14, 18);
                    path.AddBezier(14, 18, 15, 20, 14, 22, 12, 22);
                    g.DrawPath(p, path);
                }
                Dot(g, 6.5f, 12, 1.4f, color);
                Dot(g, 9, 7.5f, 1.4f, color);
                Dot(g, 14.2f, 7, 1.4f, color);
                Dot(g, 17.7f, 10.6f, 1.4f, color);
                break;
            case 1:
                g.DrawRoundedRectangle(p, new RectangleF(2.5f, 3.5f, 19, 14.5f), new SizeF(2.5f, 2.5f));
                g.DrawLine(p, 8, 21, 16, 21);
                g.DrawLine(p, 12, 18, 12, 21);
                g.DrawLine(p, 7, 8, 12, 8);
                g.DrawLine(p, 7, 11, 10, 11);
                break;
            case 2:
                g.DrawLines(p, new PointF[] { new(3.5f, 3), new(3.5f, 21), new(21, 21) });
                g.DrawLine(p, 8.5f, 16, 8.5f, 11);
                g.DrawLine(p, 13.5f, 16, 13.5f, 5);
                g.DrawLine(p, 18.5f, 16, 18.5f, 8);
                break;
            case 3:
                g.DrawRoundedRectangle(p, new RectangleF(1.5f, 5, 21, 14), new SizeF(2.5f, 2.5f));
                for (int i = 0; i < 5; i++)
                {
                    Dot(g, 5.6f + 3.2f * i, 9, 1, color);
                    Dot(g, 5.6f + 3.2f * i, 12, 1, color);
                }
                g.DrawLine(p, 8, 15, 16, 15);
                break;
            default:
                var teeth = new PointF[24];
                for (int i = 0; i < teeth.Length; i++)
                {
                    float angle = (i - .5f) * MathF.PI / 12, r = i % 4 < 2 ? 10 : 8;
                    teeth[i] = new PointF(12 + MathF.Sin(angle) * r, 12 - MathF.Cos(angle) * r);
                }
                g.DrawPolygon(p, teeth);
                g.DrawEllipse(p, 8.7f, 8.7f, 6.6f, 6.6f);
                break;
        }
        g.Restore(state);
    }

    // 140 × 56 的缩略图坐标系，各样式在小窗口内等比缩放。
    void Thumbnail(Graphics g, float w, float h)
    {
        var state = g.Save();
        float scale = Math.Min(1, Math.Min(w * .85f / 140, (h - 7) / 56));
        if (scale <= 0) { g.Restore(state); return; }
        g.TranslateTransform(w / 2 - 70 * scale, h / 2 - 28 * scale + 2);
        g.ScaleTransform(scale, scale);
        var bg = Renderer.Hex("#0E151F");
        var mid = Renderer.Hex("#73849A");
        var light = Renderer.Hex("#C8D3E1");
        var hi = Renderer.Hex("#7DCFFF");
        void Line(float x, float y, float len, Color c) => Box(g, new(x, y, len, 2.6f), 1, c);
        void Fps(float x, float y, bool big = false)
        {
            float fs = big ? 16 : 11, dx = big ? 30 : 21;
            Caption(g, "144", new(x, y - fs, dx + 2, fs + 4), fs, hi, true, StringAlignment.Near, "Segoe UI");
            Caption(g, "FPS", new(x + dx, y - fs * .6f, 20, fs * .6f + 3), big ? 8.5f : 6.5f, light, true, StringAlignment.Near, "Segoe UI");
        }
        if (Index == 0)
        {
            Box(g, new(7, 17, 126, 23), 4, bg, Renderer.Hex("#476077"));
            Fps(14, 32);
            using var separator = new Pen(HoverEdge);
            g.DrawLine(separator, 53, 23, 53, 34);
            for (int i = 0; i < 3; i++)
            {
                Line(60 + i * 23, 24, 15, mid);
                Line(60 + i * 23, 30, 10 + i * 2, light);
            }
        }
        else if (Index == 2)
        {
            Box(g, new(38, 14, 64, 28), 5, bg, HoverEdge);
            Fps(47, 33.5f, true);
        }
        else
        {
            bool detail = Index == 3;
            int x = detail ? 39 : 47;
            Box(g, new(detail ? 32 : 41, 2, detail ? 76 : 58, 52), 4, bg, HoverEdge);
            Fps(x, 15);
            using var graph = Stroke(hi, 1.3f);
            g.DrawLines(graph, new PointF[] { new(x, 25), new(x + 6, 24), new(x + 9, 25), new(x + 15, 21),
                new(x + 19, 24), new(x + 27, 23), new(x + 31, 25), new(x + 37, 20), new(x + 40, 23), new(x + 46, 22) });
            if (detail)
            {
                Line(86, 10, 15, mid);
                Line(89, 15, 12, light);
                Line(88, 22, 13, mid);
            }
            for (int i = 0; i < 3; i++)
            {
                int y = 31 + i * 6;
                if (detail)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        Line(39 + k * 34, y, 9, mid);
                        Line(51 + k * 34, y, 9 + (i + k) % 3 * 3, light);
                    }
                }
                else
                {
                    Line(47, y, 12, mid);
                    Line(68, y, 25, HoverEdge);
                    Line(68, y, i == 0 ? 20 : i == 1 ? 13 : 17, light);
                }
            }
        }
        g.Restore(state);
    }

    void KeyCaps(Graphics g, float w, float h, Color fg)
    {
        var labels = Text.Split(" + ", StringSplitOptions.RemoveEmptyEntries);
        bool dock = Kind == ButtonKind.DockKey;
        using var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fmt = StringFormat.GenericTypographic;
        float[] widths = labels.Select(k => Math.Max(25, 14 + g.MeasureString(k, font, PointF.Empty, fmt).Width)).ToArray();
        float total = widths.Sum() + 17 * (labels.Length - 1);
        if (total > w - 3 || !Text.Contains(" + "))
        {
            Caption(g, Text, new(1, 0, w - 2, h), dock ? 12 : 13, fg, false, dock ? StringAlignment.Near : StringAlignment.Center);
            return;
        }
        float x = dock ? 1 : (w - total) / 2;
        for (int i = 0; i < labels.Length; i++)
        {
            var rect = new RectangleF(x, h / 2 - 11.5f, widths[i], 23);
            Box(g, rect, 5, _hover ? HoverBg : Renderer.Hex("#20252E"), _hover ? HoverEdge : Renderer.Hex("#333A44"));
            Caption(g, labels[i], rect, 12, Label, family: "Segoe UI Semibold");
            x += widths[i];
            if (i < labels.Length - 1) Caption(g, "+", new(x, 0, 17, h), 12, Faint);
            x += 17;
        }
    }
}
