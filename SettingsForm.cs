using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FpsOverlay;

/// <summary>配置与叠加层共享 AppSettings。预览只在打开窗口时创建，使用单独的渲染器。</summary>
sealed partial class SettingsForm : Form
{
    static readonly Color Bg = Renderer.Hex("#101319"), Side = Renderer.Hex("#15191F"),
        Surface = Renderer.Hex("#191E26"), Fg = Renderer.Hex("#EDF2FA"), Muted = Renderer.Hex("#A3ADBC"),
        Line = Renderer.Hex("#2B323C"), Blue = Renderer.Hex("#6DC6FF"), Warning = Renderer.Hex("#FFBE70");

    static readonly string[] PageNames = ["外观", "位置", "显示项", "热键", "通用"];
    readonly AppSettings _c;
    readonly bool _isAdmin;
    readonly Action _changed, _hotkeysChanged, _sourceChanged, _toggleVisible;
    readonly Func<bool> _isVisible;
    readonly SettingsPreview _preview;
    readonly SettingsButton[] _nav = new SettingsButton[PageNames.Length];
    readonly SettingsButton _power, _dockKey, _reset;
    readonly Panel _scroll = new() { AutoScroll = true, BackColor = Bg };
    readonly Page[] _pages = new Page[PageNames.Length];
    readonly List<Action> _sync = [];
    int _page, _side, _edge, _header;
    float _ui = 1;
    bool _ready, _arranging;

    // 每页只创建一次。控件与装饰线共用以逻辑像素表示的布局。
    sealed class Page : Panel
    {
        public Func<int, bool, int> Arrange = null!;
        public Page()
        {
            BackColor = Bg;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Visible = false;
        }
    }

    public SettingsForm(AppSettings cfg, bool isAdmin, Action changed, Action hotkeysChanged,
        Action sourceChanged, Func<bool>? isVisible = null, Action? toggleVisible = null)
    {
        _c = cfg; _isAdmin = isAdmin;
        _changed = changed; _hotkeysChanged = hotkeysChanged; _sourceChanged = sourceChanged;
        _isVisible = isVisible ?? (() => true);
        _toggleVisible = toggleVisible ?? (() => { });

        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        Text = "FpsOverlay · 性能悬浮窗设置";
        BackColor = Bg; ForeColor = Fg;
        DoubleBuffered = true; ResizeRedraw = true;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false; KeyPreview = true;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        float scale = DeviceDpi / 96f;
        MinimumSize = new Size(Math.Min(760, area.Width), Math.Min(520, area.Height));
        ClientSize = new Size(Math.Min((int)(1136 * scale), Math.Max(690, area.Width - 48)),
                              Math.Min((int)(820 * scale), Math.Max(440, area.Height - 72)));

        for (int i = 0; i < PageNames.Length; i++)
        {
            int n = i;
            _nav[i] = ButtonFor(this, ButtonKind.Nav, PageNames[i], () => ShowPage(n), i, Side);
        }
        _power = ButtonFor(this, ButtonKind.Toggle, "显示悬浮窗", () => { _toggleVisible(); SyncFromSettings(); }, bg: Side);
        _dockKey = ButtonFor(this, ButtonKind.DockKey, "", () => ShowPage(3), bg: Side);
        _dockKey.AccessibleName = "编辑显示悬浮窗热键";
        _reset = ButtonFor(this, ButtonKind.Reset, "恢复默认", ResetPage);
        _preview = new SettingsPreview(_c, () => { SyncControls(); _changed(); }) { BackColor = Bg };
        Controls.Add(_preview);
        Controls.Add(_scroll);
        for (int i = 0; i < _pages.Length; i++) _scroll.Controls.Add(_pages[i] = new Page());
        BuildAppearance(_pages[0]);
        BuildPosition(_pages[1]);
        BuildMetrics(_pages[2]);
        BuildHotkeys(_pages[3]);
        BuildGeneral(_pages[4]);
        _ready = true;
        ShowPage(0);
        ResumeLayout();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int enabled = 1;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); ArrangeWindow(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); ArrangeWindow(); }
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ArrangeWindow(); }

    public void ShowPage(int index)
    {
        CancelCapture();
        _scroll.AutoScrollPosition = Point.Empty;
        if (index != _page) _pages[_page].Visible = false;
        _page = index;
        for (int i = 0; i < _nav.Length; i++) _nav[i].Selected = i == index;
        _preview.Positioning = index == 1;
        ArrangeWindow();
        _pages[index].Visible = true;
        SyncFromSettings();
        Invalidate();
    }

    void SyncControls()
    {
        _power.Selected = _isVisible();
        _dockKey.Text = _c.ToggleKey.ToString();
        foreach (var sync in _sync) sync();
        _pages[_page].Invalidate();
    }

    public void SyncFromSettings()
    {
        SyncControls();
        _preview.RefreshPreview();
    }

    void ApplyChanges()
    {
        SyncFromSettings();
        _changed();
    }

    static SettingsButton ButtonFor(Control parent, ButtonKind kind, string text, Action click, int index = 0, Color? bg = null)
    {
        var button = new SettingsButton(kind, text, index) { BackColor = bg ?? Bg, AccessibleName = text };
        button.Click += (_, _) => click();
        parent.Controls.Add(button);
        return button;
    }

    int Px(float n) => (int)Math.Round(n * _ui);
    Rectangle Box(float x, float y, float w, float h) => Rectangle.FromLTRB(Px(x), Px(y), Px(x + w), Px(y + h));

    void Place(Control control, float x, float y, float w, float h)
    {
        switch (control)
        {
            case SettingsButton b: b.UiScale = _ui; break;
            case SettingsPreview v: v.UiScale = _ui; break;
            case PercentageSlider s: s.UiScale = _ui; break;
            case SettingsList l: l.UiScale = _ui; break;
        }
        control.Bounds = Box(x, y, w, h);
    }

    void ArrangeWindow()
    {
        if (!_ready || _arranging || WindowState == FormWindowState.Minimized || ClientSize.Width == 0) return;
        _arranging = true;
        try
        {
            // 窄屏先压缩间距，剩余高度不足时仅让下方表单滚动，始终保留预览。
            _ui = Math.Min(DeviceDpi / 96f, Math.Min(ClientSize.Width / 914f, ClientSize.Height / 475f));
            int w = (int)Math.Round(ClientSize.Width / _ui), h = (int)Math.Round(ClientSize.Height / _ui);
            bool narrow = w < 1030, compact = h < 785;
            _side = narrow ? 178 : 204;
            _edge = narrow ? 21 : 32;
            _header = compact ? 65 : 84;
            int x = _side + _edge, width = w - x - _edge;
            int previewHeight = compact ? Math.Clamp(h - 476, 148, 226) : Math.Clamp(h - 566, 218, 345);
            for (int i = 0; i < _nav.Length; i++)
                Place(_nav[i], 14, _header + 9 + i * 52, _side - 29, 46);
            Place(_power, _side - 61, h - 87, 40, 26);
            Place(_dockKey, 19, h - 51, _side - 36, 28);
            Place(_reset, x + width - 104, (_header - 34) / 2, 104, 34);
            Place(_preview, x, _header, width, previewHeight);
            int top = _header + previewHeight;
            Place(_scroll, x, top, width, Math.Max(1, h - top));
            var page = _pages[_page];
            page.SuspendLayout();
            int height = page.Arrange(width, compact);
            if (Px(height) > _scroll.Height)
            {
                width -= (int)Math.Ceiling((SystemInformation.VerticalScrollBarWidth + 4) / _ui);
                height = page.Arrange(width, compact);
            }
            page.Size = new Size(Px(width), Px(height));
            page.Location = _scroll.AutoScrollPosition;
            page.ResumeLayout(false);
            page.Invalidate(true);
            Invalidate();
        }
        finally { _arranging = false; }
    }

    void LabelAt(Graphics g, string text, int x, int y, int width, int height, float size = 14,
        bool bold = false, Color? color = null, bool right = false, string family = "Microsoft YaHei UI")
    {
        using var font = new Font(family, size * _ui, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, text, font, Box(x, y, width, height), color ?? Fg,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (right ? TextFormatFlags.Right : 0));
    }

    void Rule(Graphics g, int x, int y, int width)
    {
        using var pen = new Pen(Line);
        g.DrawLine(pen, Px(x), Px(y), Px(x + width), Px(y));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_ready) return;
        var g = e.Graphics;
        int h = (int)Math.Round(ClientSize.Height / _ui);
        using var navBg = new SolidBrush(Side);
        g.FillRectangle(navBg, 0, 0, Px(_side), ClientSize.Height);
        using var edge = new Pen(Line);
        g.DrawLine(edge, Px(_side) - 1, 0, Px(_side) - 1, ClientSize.Height);
        int logoX = _side < 200 ? 15 : 24, logoY = (_header - 34) / 2;
        var logo = Box(logoX, logoY, 34, 34);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var gradient = new LinearGradientBrush(logo, Renderer.Hex("#8CE4FF"), Renderer.Hex("#3D98FF"), 48f))
            g.FillRoundedRectangle(gradient, logo, new SizeF(18 * _ui, 18 * _ui));
        using var pulse = new Pen(Renderer.Hex("#081727"), 2.7f * _ui)
            { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        PointF P(float x, float y) => new((logoX + x) * _ui, (logoY + y) * _ui);
        g.DrawLines(pulse, new PointF[] { P(5,18), P(11,18), P(15,8), P(20,26), P(23,15), P(25,18), P(29,18) });
        LabelAt(g, "FpsOverlay", logoX + 43, 0, _side - logoX - 44, _header, _side < 200 ? 18 : 20, true, family: "Segoe UI");
        LabelAt(g, PageNames[_page], _side + _edge, 0, 220, _header, 25, true);
        LabelAt(g, "显示悬浮窗", 21, h - 87, _side - 84, 26);
        Rule(g, 16, h - 107, _side - 33);
        if (h > 605)
        {
            var state = g.Save();
            g.SetClip(new Rectangle(0, 0, Px(_side) - 1, ClientSize.Height));
            g.ScaleTransform(_ui, _ui);
            g.TranslateTransform(0, h - 292);
            for (int i = 0; i < 22; i++)
            {
                using var pen = new Pen(Color.FromArgb(18 + (int)(Math.Sin(i * .145) * 32), 67, 133, 174), .75f);
                g.DrawBeziers(pen, new PointF[] { new(-15,100+i*4), new(31,26+i*6), new(53,164-i*1.8f),
                    new(106,84+i*3), new(159,4+i*7.8f), new(161,44+i*5), new(222,50+i*3) });
            }
            g.Restore(state);
        }
    }

    void ResetPage()
    {
        string detail = _page == 4 && _c.AutoStart ? "这会同时关闭开机自动启动。" : "其他页面的设置会保留。";
        if (MessageBox.Show(this, $"恢复「{PageNames[_page]}」的默认设置？\n{detail}", "恢复默认",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        CancelCapture();
        var defaults = new AppSettings();
        switch (_page)
        {
            case 0:
                _c.Style = defaults.Style; _c.Theme = defaults.Theme; _c.Accent = defaults.Accent;
                _c.Opacity = defaults.Opacity; _c.FontScale = defaults.FontScale;
                break;
            case 1:
                _c.Monitor = defaults.Monitor; _c.Position = defaults.Position; _c.CustomPos = false;
                _c.PosX = _c.PosY = 0; _c.Locked = defaults.Locked;
                break;
            case 2:
                _c.Metrics = defaults.Metrics;
                break;
            case 3:
                _c.ToggleKey = defaults.ToggleKey; _c.StyleKey = defaults.StyleKey; _c.PositionKey = defaults.PositionKey;
                _hotkeysChanged();
                break;
            case 4:
                if (_c.AutoStart && !SetAutoStart(false)) return;
                _c.AutoStart = false; _c.IntervalMs = defaults.IntervalMs; _c.OnlyInGames = defaults.OnlyInGames;
                break;
        }
        ApplyChanges();
    }

    /// <summary>开机自启需要带管理员权限启动，所以用计划任务而不是注册表启动项。</summary>
    bool SetAutoStart(bool on)
    {
        if (!_isAdmin)
        {
            MessageBox.Show(this, "设置开机自启需要管理员身份。请先在托盘菜单选择「以管理员身份重启」。",
                "性能悬浮窗", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        try
        {
            string args = on
                ? $"/create /tn FpsOverlay /tr \"\\\"{Environment.ProcessPath}\\\"\" /sc onlogon /rl highest /f"
                : "/delete /tn FpsOverlay /f";
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true });
            if (p != null && p.WaitForExit(8000) && p.ExitCode == 0) return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        MessageBox.Show(this, "计划任务未能更新。请在任务计划程序中检查 FpsOverlay 的状态。", "无法更改开机自启",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _sourceChanged();
        base.OnFormClosed(e);
    }
}
