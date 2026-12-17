using System.Diagnostics;

namespace FpsOverlay;

/// <summary>
/// 配置窗口：左侧分类导航，右侧一次只显示一页。只在打开时创建，所有改动立即生效，关闭时保存。
/// </summary>
sealed class SettingsForm : Form
{
    static readonly Color Bg = Renderer.Hex("#12151C"), NavBg = Renderer.Hex("#171B24"), Surface = Renderer.Hex("#1B1F29"),
        Fg = Renderer.Hex("#F2F4F7"), Muted = Renderer.Hex("#B4BCC8"), Line = Renderer.Hex("#3A4150"),
        Selected = Renderer.Hex("#2B5E3F"), WarnC = Renderer.Hex("#FFB454");

    static readonly string[] PageNames = ["外观", "位置", "显示项", "热键", "通用"];
    static readonly string[] Accents = ["#7CF29A", "#5CC8FF", "#FFD166", "#FFFFFF"];
    static readonly int[] Intervals = [500, 1000, 2000];
    const int PageWidth = 500;

    readonly AppSettings _c;
    readonly bool _isAdmin;
    readonly Action _changed, _hotkeysChanged, _sourceChanged;
    readonly Panel _content;
    readonly List<FlowLayoutPanel> _pages = new();
    readonly List<RadioButton> _navBtns = new(), _styleBtns = new(), _posBtns = new();
    FlowLayoutPanel _root = null!;     // 正在构建的那一页
    CheckBox _unlock = null!;
    Label _posState = null!;
    Button? _capBtn;
    Hotkey? _capKey;
    bool _syncing;

    public SettingsForm(AppSettings cfg, bool isAdmin, Action changed, Action hotkeysChanged, Action sourceChanged)
    {
        _c = cfg; _isAdmin = isAdmin;
        _changed = changed; _hotkeysChanged = hotkeysChanged; _sourceChanged = sourceChanged;

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "性能悬浮窗 - 设置";
        BackColor = Bg; ForeColor = Fg;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(700, 560);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        // 先加内容区（Fill），再加导航（Left）：WinForms 按相反顺序停靠
        _content = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        Controls.Add(_content);

        var nav = new FlowLayoutPanel
        {
            Dock = DockStyle.Left, Width = 150, BackColor = NavBg, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(10, 16, 10, 10),
        };
        Controls.Add(nav);
        for (int i = 0; i < PageNames.Length; i++)
        {
            int page = i;
            var b = new RadioButton
            {
                Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = PageNames[i], Size = new Size(130, 40),
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0), BackColor = NavBg,
                ForeColor = Fg, Margin = new Padding(0, 0, 0, 4), AutoSize = false,
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.CheckedBackColor = Renderer.Hex("#262C39");
            b.FlatAppearance.MouseOverBackColor = Renderer.Hex("#20252F");
            b.CheckedChanged += (_, _) => { if (b.Checked) ShowPage(page); };
            _navBtns.Add(b);
            nav.Controls.Add(b);
        }

        BuildAppearance();
        BuildPosition();
        BuildMetrics();
        BuildHotkeys();
        BuildGeneral();
        _navBtns[0].Checked = true;
    }

    public void ShowPage(int index)
    {
        CancelCapture();
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
        if (!_navBtns[index].Checked) _navBtns[index].Checked = true;
    }

    // ---------- 各页 ----------

    void BuildAppearance()
    {
        NewPage("外观");

        Header("悬浮样式");
        var styles = Row();
        string[] names = ["A 横条", "B 竖排面板", "C 极简角标", "D 详细面板"];
        for (int i = 0; i < 4; i++)
        {
            int v = i;
            var b = Pill(names[i], 116, 40, _c.Style == i, () => { _c.Style = v; _changed(); });
            _styleBtns.Add(b);
            styles.Controls.Add(b);
        }

        Header("主题配色");
        var themes = Row();
        RadioButton followTheme = null!;
        for (int i = 0; i < Theme.All.Length; i++)
        {
            int v = i;
            var t = Theme.All[i];
            Color bg = Renderer.Hex(t.Bg), ac = Renderer.Hex(t.Accent);
            // 每个按钮直接用该主题的底色和强调色，当作预览
            var b = Pill(t.Name, 76, 40, _c.Theme == i, () =>
            {
                _c.Theme = v; _c.Accent = "";   // 换主题时强调色回到主题自带的
                _syncing = true; followTheme.Checked = true; _syncing = false;
                _changed();
            });
            b.BackColor = bg; b.ForeColor = ac;
            b.Font = new Font(Font, FontStyle.Bold);
            b.FlatAppearance.CheckedBackColor = bg;
            b.FlatAppearance.MouseOverBackColor = bg;
            b.FlatAppearance.MouseDownBackColor = bg;
            b.FlatAppearance.BorderSize = 2;
            b.FlatAppearance.BorderColor = b.Checked ? ac : Line;   // 选中的用它自己的强调色描边，浅色主题上也看得清
            b.CheckedChanged += (_, _) => b.FlatAppearance.BorderColor = b.Checked ? ac : Line;
            themes.Controls.Add(b);
        }

        Header("强调色");
        var colors = Row();
        followTheme = Pill("随主题", 76, 40, _c.Accent.Length == 0, () => { _c.Accent = ""; _changed(); });
        followTheme.FlatAppearance.BorderSize = 2;
        colors.Controls.Add(followTheme);
        foreach (var hex in Accents)
        {
            var color = Renderer.Hex(hex);
            var b = Pill("", 40, 40, string.Equals(_c.Accent, hex, StringComparison.OrdinalIgnoreCase),
                () => { _c.Accent = hex; _changed(); });
            b.AccessibleName = hex;
            b.BackColor = color;
            b.FlatAppearance.CheckedBackColor = color;
            b.FlatAppearance.MouseOverBackColor = color;
            b.FlatAppearance.MouseDownBackColor = color;
            b.FlatAppearance.BorderSize = 3;
            b.FlatAppearance.BorderColor = b.Checked ? Fg : Bg;
            b.CheckedChanged += (_, _) => b.FlatAppearance.BorderColor = b.Checked ? Fg : Bg;
            colors.Controls.Add(b);
        }

        Slider("底板不透明度", 40, 100, _c.Opacity, v => _c.Opacity = v);
        Slider("字体大小", 60, 250, _c.FontScale, v => _c.FontScale = v);
        Note("面板边框会随字体大小和显示内容自动伸缩。");
    }

    void BuildPosition()
    {
        NewPage("位置");

        Header("显示屏幕");
        var screens = Screen.AllScreens;
        var monCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, FlatStyle = FlatStyle.Flat,
            BackColor = Surface, ForeColor = Fg, AccessibleName = "显示屏幕", Margin = new Padding(0, 0, 0, 2),
        };
        monCombo.Items.Add("跟随前台窗口所在的屏幕");
        int monSel = 0;
        for (int i = 0; i < screens.Length; i++)
        {
            var b = screens[i].Bounds;
            monCombo.Items.Add($"屏幕 {i + 1}{(screens[i].Primary ? "（主屏）" : "")}  {b.Width}×{b.Height}");
            if (string.Equals(screens[i].DeviceName, _c.Monitor, StringComparison.OrdinalIgnoreCase)) monSel = i + 1;
        }
        monCombo.SelectedIndex = monSel;
        monCombo.SelectedIndexChanged += (_, _) =>
        {
            int i = monCombo.SelectedIndex;
            _c.Monitor = i <= 0 ? "" : screens[i - 1].DeviceName;
            _changed();
        };
        _root.Controls.Add(monCombo);

        Header("预设位置");
        var grid = Row(3 * 46);
        string[] posNames = ["左上", "顶部居中", "右上", "左侧居中", "屏幕中央", "右侧居中", "左下", "底部居中", "右下"];
        for (int i = 0; i < 9; i++)
        {
            int v = i;
            var b = Pill("", 40, 40, !_c.CustomPos && _c.Position == i,
                () => { _c.Position = v; _c.CustomPos = false; UpdatePosState(); _changed(); });
            b.AccessibleName = posNames[i];
            b.AutoCheck = false;   // 自定义位置时九个都不选中，所以选中状态由代码控制
            b.Click += (_, _) =>
            {
                _syncing = true;
                foreach (var o in _posBtns) o.Checked = o == b;
                _syncing = false;
                _c.Position = v; _c.CustomPos = false; UpdatePosState(); _changed();
            };
            _posBtns.Add(b);
            grid.Controls.Add(b);
        }

        Header("自定义位置");
        _unlock = Check("解锁悬浮窗，用鼠标拖到任意位置", !_c.Locked, 420);
        _unlock.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            _c.Locked = !_unlock.Checked;
            _changed();
        };
        _root.Controls.Add(_unlock);
        Note("解锁时悬浮窗带彩色边框，会拦截鼠标点击；拖到合适的位置后取消勾选即锁定，锁定后鼠标可以穿透到游戏。\n" +
             "也可以在托盘菜单里切换「解锁位置」。点上面任一预设位置会放弃自定义位置。");
        _posState = Note("");
        _posState.ForeColor = Fg;
        UpdatePosState();
    }

    void UpdatePosState() =>
        _posState.Text = _c.CustomPos ? "当前使用：自定义位置（拖动得到）" : "当前使用：预设位置";

    void BuildMetrics()
    {
        NewPage("显示项");
        MetricGroup("帧率", (Metric.Fps, "FPS"), (Metric.FrameTime, "帧时间和曲线"), (Metric.Low1, "1% Low"));
        MetricGroup("CPU", (Metric.CpuLoad, "占用"), (Metric.CpuTemp, "温度"), (Metric.CpuPower, "功耗"));
        MetricGroup("GPU", (Metric.GpuLoad, "占用"), (Metric.GpuTemp, "温度"), (Metric.GpuPower, "功耗"),
            (Metric.Fan, "风扇转速"), (Metric.Vram, "显存"));
        MetricGroup("内存", (Metric.Ram, "内存用量"));
        if (!_isAdmin) Note("CPU 温度和功耗需要安装 PawnIO 驱动并以管理员身份运行，否则显示为 --。").ForeColor = WarnC;
    }

    void MetricGroup(string title, params (Metric Metric, string Label)[] items)
    {
        Header(title);
        var row = Row();
        foreach (var (metric, label) in items)
        {
            var cb = Check(label, _c.Has(metric), 150);
            cb.CheckedChanged += (_, _) => { _c.Set(metric, cb.Checked); _changed(); };
            row.Controls.Add(cb);
        }
    }

    void BuildHotkeys()
    {
        NewPage("热键");
        Header("全局热键");
        HotkeyRow("显示 / 隐藏悬浮窗", _c.ToggleKey);
        HotkeyRow("切换到下一个样式", _c.StyleKey);
        HotkeyRow("切换预设位置", _c.PositionKey);
        Note("点击热键后按下新的组合键即可修改，Esc 放弃修改。\n点「清除」可停用该热键；必须带 Ctrl、Shift 或 Alt。");
    }

    void BuildGeneral()
    {
        NewPage("通用");

        Header("显示时机");
        var gameOnly = Check("仅在全屏游戏时显示（关闭则始终显示）", _c.OnlyInGames, 420);
        gameOnly.CheckedChanged += (_, _) => { _c.OnlyInGames = gameOnly.Checked; _changed(); };
        _root.Controls.Add(gameOnly);

        Header("性能");
        var intervalRow = Row();
        intervalRow.Controls.Add(new Label
        {
            Text = "数据刷新间隔", AutoSize = false, Size = new Size(140, 30), TextAlign = ContentAlignment.MiddleLeft,
        });
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, FlatStyle = FlatStyle.Flat,
            BackColor = Surface, ForeColor = Fg, AccessibleName = "数据刷新间隔",
        };
        combo.Items.AddRange(["0.5 秒", "1 秒", "2 秒"]);
        combo.SelectedIndex = Math.Max(0, Array.IndexOf(Intervals, _c.IntervalMs));
        combo.SelectedIndexChanged += (_, _) => { _c.IntervalMs = Intervals[combo.SelectedIndex]; _changed(); };
        intervalRow.Controls.Add(combo);
        Note("间隔越长占用越低。");

        Header("启动");
        var auto = Check("开机自动启动（以管理员身份）", _c.AutoStart, 420);
        auto.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            if (!SetAutoStart(auto.Checked))
            {
                _syncing = true; auto.Checked = _c.AutoStart; _syncing = false;
                return;
            }
            _c.AutoStart = auto.Checked;
        };
        _root.Controls.Add(auto);

        if (FrameSource.FindExe() == null)
            Note("未找到 PresentMon：把它的 exe 放到程序目录的 tools 子目录后，帧率才会有读数。").ForeColor = WarnC;
        else if (!_isAdmin)
            Note("当前不是管理员身份：CPU 温度和功耗读不到。可在托盘菜单选择「以管理员身份重启」。").ForeColor = WarnC;
    }

    // ---------- 构件 ----------

    void NewPage(string title)
    {
        _root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            Padding = new Padding(26, 14, 20, 20), Visible = false, BackColor = Bg,
        };
        _root.Controls.Add(new Label
        {
            Text = title, AutoSize = true, Font = new Font(Font.FontFamily, 15f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2),
        });
        _pages.Add(_root);
        _content.Controls.Add(_root);
    }

    Label Header(string text)
    {
        var l = new Label
        {
            Text = text, AutoSize = true, Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold),
            Margin = new Padding(0, 16, 0, 6),
        };
        _root.Controls.Add(l);
        return l;
    }

    Label Note(string text)
    {
        var l = new Label
        {
            Text = text, AutoSize = true, ForeColor = Muted, MaximumSize = new Size(PageWidth, 0), Margin = new Padding(0, 4, 0, 0),
        };
        _root.Controls.Add(l);
        return l;
    }

    FlowLayoutPanel Row(int maxWidth = PageWidth)
    {
        var p = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
            MaximumSize = new Size(maxWidth, 0), Margin = new Padding(0),
        };
        _root.Controls.Add(p);
        return p;
    }

    void Slider(string title, int min, int max, int value, Action<int> set)
    {
        var head = Header($"{title}  {value}%");
        var track = new TrackBar
        {
            Minimum = min, Maximum = max, SmallChange = 5, LargeChange = 20, TickStyle = TickStyle.None,
            Value = Math.Clamp(value, min, max), Width = 340, Height = 30, AutoSize = false, Margin = new Padding(0),
            AccessibleName = title,
        };
        track.ValueChanged += (_, _) =>
        {
            set(track.Value);
            head.Text = $"{title}  {track.Value}%";
            _changed();
        };
        _root.Controls.Add(track);
    }

    RadioButton Pill(string text, int w, int h, bool on, Action pick)
    {
        var b = new RadioButton
        {
            Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = text, Size = new Size(w, h),
            TextAlign = ContentAlignment.MiddleCenter, Checked = on, BackColor = Surface, ForeColor = Fg,
            Margin = new Padding(0, 0, 6, 6), AutoSize = false,
        };
        b.FlatAppearance.BorderColor = Line;
        b.FlatAppearance.CheckedBackColor = Selected;
        b.CheckedChanged += (_, _) => { if (b.Checked && !_syncing && b.AutoCheck) pick(); };
        return b;
    }

    CheckBox Check(string text, bool on, int width) => new()
    {
        Text = text, Checked = on, AutoSize = false, Size = new Size(width, 30), ForeColor = Fg,
        Margin = new Padding(0, 0, 6, 0),
    };

    void HotkeyRow(string label, Hotkey key)
    {
        var row = Row();
        row.Controls.Add(new Label
        {
            Text = label, AutoSize = false, Size = new Size(190, 34), TextAlign = ContentAlignment.MiddleLeft,
        });
        var b = new Button
        {
            Text = key.ToString(), Size = new Size(190, 34), FlatStyle = FlatStyle.Flat, BackColor = Surface,
            ForeColor = Fg, Font = new Font("Consolas", 9.5f), Margin = new Padding(0, 0, 0, 6),
            AccessibleName = label,
        };
        b.FlatAppearance.BorderColor = Line;
        b.Click += (_, _) =>
        {
            CancelCapture();
            _capBtn = b; _capKey = key;
            b.Text = "按下组合键…";
        };
        b.LostFocus += (_, _) => { if (_capBtn == b) CancelCapture(); };
        row.Controls.Add(b);

        var clear = new Button
        {
            Text = "清除", Size = new Size(64, 34), FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Muted,
            Margin = new Padding(6, 0, 0, 6), AccessibleName = "清除热键：" + label,
        };
        clear.FlatAppearance.BorderColor = Line;
        clear.Click += (_, _) =>
        {
            CancelCapture();
            key.Mods = 0; key.Key = 0;
            b.Text = key.ToString();
            _hotkeysChanged();
        };
        row.Controls.Add(clear);
    }

    // ---------- 行为 ----------

    void CancelCapture()
    {
        if (_capBtn != null && _capKey != null) _capBtn.Text = _capKey.ToString();
        _capBtn = null; _capKey = null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capBtn == null || _capKey == null) return base.ProcessCmdKey(ref msg, keyData);

        var code = keyData & Keys.KeyCode;
        if (code == Keys.Escape) { CancelCapture(); return true; }
        if (code is Keys.Delete or Keys.Back && (keyData & Keys.Modifiers) == 0)
        {
            _capKey.Mods = 0; _capKey.Key = 0;   // 捕获中按 Delete / 退格：停用这个热键
            CancelCapture();
            _hotkeysChanged();
            return true;
        }
        if (code is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;

        int mods = ((keyData & Keys.Control) != 0 ? 2 : 0) | ((keyData & Keys.Shift) != 0 ? 4 : 0) |
                   ((keyData & Keys.Alt) != 0 ? 1 : 0);
        if (mods == 0) return true;   // 必须带修饰键，避免抢走游戏里的普通按键

        _capKey.Mods = mods;
        _capKey.Key = (int)code;
        CancelCapture();
        _hotkeysChanged();
        return true;
    }

    /// <summary>热键、托盘菜单或拖动改了样式/位置/锁定状态后，让窗口里的显示跟上。</summary>
    public void SyncFromSettings()
    {
        _syncing = true;
        for (int i = 0; i < _styleBtns.Count; i++) _styleBtns[i].Checked = i == _c.Style;
        for (int i = 0; i < _posBtns.Count; i++) _posBtns[i].Checked = !_c.CustomPos && i == _c.Position;
        _unlock.Checked = !_c.Locked;
        UpdatePosState();
        _syncing = false;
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
            if (p == null) return false;
            p.WaitForExit(8000);
            return p.HasExited && (p.ExitCode == 0 || !on);
        }
        catch { return false; }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _sourceChanged();
        base.OnFormClosed(e);
    }
}
