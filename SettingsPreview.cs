using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FpsOverlay;

/// <summary>只用示例数据预览设置。位置与桌面共用“扣掉浮层后剩余可移动距离”的比例。</summary>
sealed class SettingsPreview : Control
{
    readonly AppSettings _cfg;
    readonly Action _moved;
    readonly Snapshot _demo = Snapshot.Demo();
    readonly Renderer _renderer = new();
    readonly ToolTip _tip = new();
    readonly Rectangle[] _buttons = new Rectangle[3];
    Bitmap? _scene, _hud; // _hud 归 Renderer 所有
    (int Style, int Theme, string Accent, int Opacity, int Metrics, float Scale, bool Locked) _renderKey;
    Rectangle _overlay, _travel;
    Point? _grab;
    bool _night, _positioning, _large;
    int _hover = -1, _pressed = -1, _focus;
    float _scale = 1f;
    SettingsPreview? _expanded;

    [DefaultValue(false)]
    public bool Positioning
    {
        get => _positioning;
        set { if (_positioning != value) { _positioning = value; Invalidate(); } }
    }

    [DefaultValue(false)]
    public bool Night
    {
        get => _night;
        set { if (_night != value) { _night = value; ResetScene(); } }
    }

    [DefaultValue(1f)]
    public float UiScale
    {
        get => _scale;
        set { if (_scale != value && value > 0) { _scale = value; ResetScene(); } }
    }

    public SettingsPreview(AppSettings cfg, Action moved)
    {
        _cfg = cfg;
        _moved = moved;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(16, 19, 24);
        AccessibleName = "实时预览，使用示例数据。左右键选择日景、夜景或放大，回车确认。";
    }

    public void RefreshPreview()
    {
        if (_cfg.Locked && _grab.HasValue) Capture = false;
        _expanded?.RefreshPreview();
        Invalidate();
    }

    void ResetScene()
    {
        _scene?.Dispose();
        _scene = null;
        Invalidate();
    }

    int Px(float v) => (int)MathF.Round(v * _scale);

    // 仅在首次绘制、切换昼夜或尺寸变化时解码。拖动时直接复用预缩放后的底图。
    Bitmap Scene()
    {
        if (_scene?.Size == ClientSize) return _scene;
        _scene?.Dispose();
        string resource = Night ? "FpsOverlay.SceneNight.jpg" : "FpsOverlay.SceneDay.jpg";
        using var stream = typeof(SettingsPreview).Assembly.GetManifestResourceStream(resource)!;
        using var source = new Bitmap(stream);
        _scene = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(_scene);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        // 窄屏保留山峰和瞭望塔，宽屏优先保留地平线。
        float ratio = Width * (float)source.Height / (Height * source.Width);
        float w = source.Width * Math.Clamp(ratio, .71f, 1f);
        float h = source.Height * Math.Clamp(1 / ratio, .65f, 1f);
        g.DrawImage(source, ClientRectangle, (source.Width - w) * .56f, (source.Height - h) * .45f,
            w, h, GraphicsUnit.Pixel);
        var bottom = new Rectangle(0, Height * 2 / 3, Width, Height - Height * 2 / 3);
        using var shade = new LinearGradientBrush(bottom, Color.Transparent, Color.FromArgb(106, 4, 13, 27), 90f);
        g.FillRectangle(shade, bottom);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int radius = Math.Min(Px(26), Math.Min(Width, Height));
        using var mask = new GraphicsPath();
        mask.AddRectangle(ClientRectangle);
        mask.AddRoundedRectangle(ClientRectangle, new Size(radius, radius));
        using var bg = new SolidBrush(BackColor);
        g.FillPath(bg, mask);
        using var edge = new Pen(Color.FromArgb(25, Color.White), _scale);
        g.DrawRoundedRectangle(edge, new Rectangle(0, 0, Width - 1, Height - 1), new Size(radius, radius));
        return _scene;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < Px(150) || Height < Px(70)) return;
        var g = e.Graphics;
        g.DrawImageUnscaled(Scene(), 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = _scale * _cfg.FontScale / 100f;
        var key = (_cfg.Style, _cfg.Theme, _cfg.Accent, _cfg.Opacity, _cfg.Metrics, scale, _cfg.Locked);
        if (_hud == null || _renderKey != key)
        {
            _hud = _renderer.Render(_demo, _cfg, scale, out _, out _);
            _renderKey = key;
        }

        int pad = Px(15), w = Width - 2 * pad, h = Height - 2 * pad;
        bool movable = Positioning || !_cfg.Locked;
        float fit = Math.Min(1f, Math.Min(w * (movable ? .77f : .94f) / _hud.Width,
            h * (movable ? .68f : 1f) / _hud.Height));
        // 横条若占满两侧，确保即使浮层居中也能在上方或下方摆下工具栏。
        if (_hud.Width * fit > Width - Px(260))
            fit = Math.Min(fit, Math.Max(Px(16), Height - Px(104)) / (float)_hud.Height);
        int ow = Math.Max(1, (int)MathF.Round(_hud.Width * fit));
        int oh = Math.Max(1, (int)MathF.Round(_hud.Height * fit));
        _travel = new Rectangle(pad, pad, w - ow, h - oh);
        double x = _cfg.CustomPos ? _cfg.PosX : _cfg.Position % 3 / 2d;
        double y = _cfg.CustomPos ? _cfg.PosY : _cfg.Position / 3 / 2d;
        _overlay = new Rectangle(pad + (int)Math.Round(x * _travel.Width), pad + (int)Math.Round(y * _travel.Height), ow, oh);
        if (fit == 1f) g.DrawImageUnscaled(_hud, _overlay.Location);
        else
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_hud, _overlay);
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
        DrawTools(g, fit);
    }

    void DrawTools(Graphics g, float fit)
    {
        int bottom = Height - Px(45), top = Px(13);
        int y = _overlay.Bottom > bottom - Px(6) && _overlay.Top >= top + Px(38) ? top : bottom;
        int side = Px(32), tx = Width - Px(122);
        // 高面板可能占满纵向空间，将控件移至另一侧，不在示例读数上绘制按钮。
        var occupied = Rectangle.Inflate(_overlay, Px(6), Px(6));
        if (occupied.IntersectsWith(new Rectangle(tx, y, Px(108), side))) tx = Px(14);
        _buttons[0] = new Rectangle(tx + Px(2), y, Px(31), side);
        _buttons[1] = new Rectangle(tx + Px(33), y, Px(31), side);
        _buttons[2] = new Rectangle(tx + Px(76), y, side, side);
        var caption = new Rectangle(Px(12), y, Px(fit < .995f ? 253 : 168), side);
        if (occupied.IntersectsWith(caption) || tx < caption.Right)
            caption.X = tx < Width / 2 ? tx + Px(116) : tx - caption.Width - Px(8);

        using var edge = new Pen(Color.FromArgb(65, Color.White), _scale);
        using var dark = new SolidBrush(Color.FromArgb(192, 7, 20, 37));
        using var stroke = new Pen(Color.White, 1.35f * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        Size corner = new(Px(14), Px(14));
        void Box(Rectangle box)
        {
            g.FillRoundedRectangle(dark, box, corner);
            g.DrawRoundedRectangle(edge, box, corner);
        }
        if (!occupied.IntersectsWith(caption) && caption.X >= 0 && caption.Right <= Width &&
            !caption.IntersectsWith(new Rectangle(tx, y, Px(108), side)))
        {
            if (y == top || caption.X != Px(12)) g.FillRoundedRectangle(dark, caption, corner);
            int cx = caption.X + Px(14), cy = y + Px(16);
            foreach (int sign in new[] { -1, 1 })
                g.DrawBezier(stroke, cx - Px(7), cy, cx - Px(3), cy + sign * Px(6),
                    cx + Px(3), cy + sign * Px(6), cx + Px(7), cy);
            g.DrawEllipse(stroke, cx - Px(2), cy - Px(2), Px(4), Px(4));
            using var font = new Font("Microsoft YaHei UI", 13 * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var small = new Font(font.FontFamily, 12 * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            void Label(string label, Font f, Color color, int offset) => TextRenderer.DrawText(g, label, f,
                new Rectangle(caption.X + Px(offset), y, caption.Width - Px(offset), side), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            Label("实时预览", font, Color.White, 31);
            int line = caption.X + Px(94);
            g.DrawLine(edge, line, cy - Px(6), line, cy + Px(6));
            Label(fit < .995f ? $"示例数据 · 适配至 {fit * 100:0}%" : "示例数据", small, Color.FromArgb(211, 223, 239), 105);
        }

        Box(new Rectangle(tx, y, Px(66), side));
        Box(_buttons[2]);
        for (int i = 0; i < 3; i++)
        {
            var area = _buttons[i];
            bool selected = i == (Night ? 1 : 0);
            if (selected || i == _hover)
            {
                using var fill = new SolidBrush(Color.FromArgb(i == _hover ? 62 : 45, Color.White));
                g.FillRoundedRectangle(fill, Rectangle.Inflate(area, -Px(1), -Px(3)), new Size(Px(5), Px(5)));
            }
            if (Focused && ShowFocusCues && _focus == i)
                g.DrawRoundedRectangle(stroke, area, corner);
            var state = g.Save();
            g.TranslateTransform(area.Left + area.Width / 2f, area.Top + area.Height / 2f);
            g.ScaleTransform(_scale, _scale);
            using var icon = new Pen(selected || i == _hover || i == 2 ? Color.White : Color.FromArgb(197, 209, 221), 1.35f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (i == 0)
            {
                g.DrawEllipse(icon, -3, -3, 6, 6);
                for (int j = 0; j < 8; j++) { g.DrawLine(icon, 0, -5.5f, 0, -6.7f); g.RotateTransform(45); }
            }
            else if (i == 1)
            {
                g.DrawBezier(icon, -1, -6, -9, -4, -6, 10, 6, 1);
                g.DrawBezier(icon, -1, -6, -2, -2, 1, 2, 6, 1);
            }
            else for (int j = 0; j < 4; j++)
            {
                int a = _large ? 2 : 6, b = 8 - a;
                g.DrawLine(icon, a, a, a, b);
                g.DrawLine(icon, a, a, b, a);
                g.RotateTransform(90);
            }
            g.Restore(state);
        }
    }

    void ActivateTool(int index)
    {
        if (index < 2) { Night = index == 1; return; }
        if (_large) { FindForm()?.Close(); return; }

        var area = Screen.FromControl(this).WorkingArea;
        using var form = new Form
        {
            Text = "性能悬浮窗 · 实时预览（Esc 返回）", KeyPreview = true,
            ShowInTaskbar = false, ShowIcon = false, StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(Px(440), Px(250)), BackColor = BackColor,
            ClientSize = new Size((int)(area.Width * .91), (int)(area.Height * .84))
        };
        var child = new SettingsPreview(_cfg, _moved)
        {
            _large = true, Night = Night, UiScale = UiScale, Positioning = Positioning,
            Dock = DockStyle.Fill, BackColor = BackColor
        };
        form.Controls.Add(child);
        form.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; form.Close(); } };
        form.DpiChanged += (_, e) => child.UiScale = e.DeviceDpiNew / 96f;
        _expanded = child;
        try { form.ShowDialog(this); }
        finally { _expanded = null; Night = child.Night; Invalidate(); }
    }

    int Hit(Point p) => Array.FindIndex(_buttons, b => b.Contains(p));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int i = Hit(e.Location);
        if (i >= 0) { _focus = _pressed = i; Focus(); }
        else if (!_cfg.Locked && _overlay.Contains(e.Location))
        {
            _grab = new Point(e.X - _overlay.X, e.Y - _overlay.Y);
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab is Point grab && !_cfg.Locked)
        {
            double x = Math.Clamp((e.X - grab.X - _travel.X) / (double)Math.Max(1, _travel.Width), 0, 1);
            double y = Math.Clamp((e.Y - grab.Y - _travel.Y) / (double)Math.Max(1, _travel.Height), 0, 1);
            if (x == _cfg.PosX && y == _cfg.PosY && _cfg.CustomPos) return;
            _cfg.PosX = x; _cfg.PosY = y; _cfg.CustomPos = true;
            Invalidate();
            _moved();
            return;
        }
        int i = Hit(e.Location);
        if (_hover != i)
        {
            _hover = i;
            _tip.SetToolTip(this, i switch { 0 => "日景", 1 => "夜景", 2 => _large ? "还原预览" : "放大预览", _ => "" });
            Invalidate();
        }
        Cursor = i >= 0 ? Cursors.Hand : !_cfg.Locked && _overlay.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) { _grab = null; _pressed = -1; }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        var pressed = _pressed;
        _grab = null;
        _pressed = -1;
        if (pressed >= 0 && pressed == Hit(e.Location)) ActivateTool(pressed);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1;
        _tip.SetToolTip(this, "");
        Invalidate();
        base.OnMouseLeave(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Right) _focus = (_focus + (e.KeyCode == Keys.Right ? 1 : 2)) % 3;
        else if (e.KeyCode is Keys.Enter or Keys.Space) ActivateTool(_focus);
        else return;
        e.SuppressKeyPress = true;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _scene?.Dispose();
            _renderer.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
