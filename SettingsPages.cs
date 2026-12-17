namespace FpsOverlay;

sealed partial class SettingsForm
{
    static readonly string[] Styles = ["横条", "竖排面板", "极简角标", "详细面板"];
    static readonly string[] Accents = ["#7CF29A", "#5CC8FF", "#FFD166", "#FFFFFF"];
    static readonly string[] Points = ["左上", "顶部居中", "右上", "左侧居中", "屏幕中央", "右侧居中", "左下", "底部居中", "右下"];

    void BuildAppearance(Page page)
    {
        SettingsButton[] Options(ButtonKind kind, string[] names, Action<int> select, Func<int, bool> active)
        {
            return names.Select((name, i) =>
            {
                var button = ButtonFor(page, kind, name, () => { select(i); ApplyChanges(); }, i);
                _sync.Add(() => button.Selected = active(i));
                return button;
            }).ToArray();
        }

        var styles = Options(ButtonKind.Style, Styles, i => _c.Style = i, i => _c.Style == i);
        var themes = Options(ButtonKind.Theme, Theme.All.Select(t => t.Name).ToArray(), i =>
        {
            if (_c.Theme != i) { _c.Theme = i; _c.Accent = ""; }
        }, i => _c.Theme == i);
        var follow = ButtonFor(page, ButtonKind.Follow, "跟随主题", () => { _c.Accent = ""; ApplyChanges(); });
        var colors = Options(ButtonKind.Color, ["薄荷绿", "天蓝", "暖黄", "白色"],
            i => _c.Accent = Accents[i], i => string.Equals(_c.Accent, Accents[i], StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < colors.Length; i++) colors[i].Swatch = Renderer.Hex(Accents[i]);
        var custom = ButtonFor(page, ButtonKind.Color, "自定义强调色", () =>
        {
            using var dialog = new ColorDialog
            {
                FullOpen = true, Color = Renderer.Hex(_c.Accent.Length > 0 ? _c.Accent : Theme.Get(_c.Theme).Accent)
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _c.Accent = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
            ApplyChanges();
        }, 4);
        var opacity = new PercentageSlider("底板不透明度", 40, 100, v => { _c.Opacity = v; ApplyChanges(); });
        var font = new PercentageSlider("整体缩放", 60, 250, v => { _c.FontScale = v; ApplyChanges(); });
        page.Controls.AddRange([opacity, font]);
        _sync.Add(() =>
        {
            follow.Selected = _c.Accent.Length == 0;
            custom.Selected = !follow.Selected && !Accents.Contains(_c.Accent, StringComparer.OrdinalIgnoreCase);
            if (custom.Selected) custom.Swatch = Renderer.Hex(_c.Accent);
            opacity.SetValue(_c.Opacity); font.SetValue(_c.FontScale);
        });

        int width = 0, styleY = 0, themeY = 0, accentY = 0, ruleY = 0;
        page.Arrange = (w, compact) =>
        {
            width = w;
            int gap = compact ? 16 : 24, labelHeight = compact ? 30 : 34;
            styleY = gap;
            int y = styleY + labelHeight;
            int styleHeight = compact ? 84 : 106;
            PlaceRow(styles, y, styleHeight);
            themeY = y + styleHeight + gap;
            int themeHeight = compact ? 38 : 43;
            PlaceRow(themes, themeY + labelHeight, themeHeight);
            accentY = themeY + labelHeight + themeHeight + (compact ? 14 : 19);
            Place(follow, 68, accentY, 96, 32);
            for (int i = 0; i < colors.Length; i++) Place(colors[i], 177 + 38 * i, accentY, 30, 32);
            Place(custom, 177 + 38 * colors.Length, accentY, 30, 32);
            ruleY = accentY + 32 + gap;
            int sliders = ruleY + (compact ? 15 : 21);
            Place(opacity, 0, sliders, (w - 40) / 2, 80);
            Place(font, (w + 40) / 2, sliders, (w - 40) / 2, 80);
            return sliders + (compact ? 95 : 106);

            void PlaceRow(Control[] controls, int top, int height)
            {
                int space = w < 760 ? 8 : 12;
                float step = (w + space) / (float)controls.Length;
                for (int i = 0; i < controls.Length; i++) Place(controls[i], i * step, top, step - space, height);
            }
        };
        page.Paint += (_, e) =>
        {
            LabelAt(e.Graphics, "悬浮窗样式", 0, styleY, width, 23, 15, true);
            LabelAt(e.Graphics, "主题配色", 0, themeY, width, 23, 15, true);
            LabelAt(e.Graphics, "强调色", 0, accentY, 64, 32, 15, true);
            Rule(e.Graphics, 0, ruleY, width);
        };
    }

    // 位置、显示项、热键和通用使用同一套标题、分组和行距。
    sealed class Rows
    {
        public int Width, Top;
        public int[] Y = [];
        public int Height(int i) => Y[i + 1] - Y[i];
        public int Middle(int i) => Y[i] + Height(i) / 2;
    }

    void Section(Page page, string title, int[] heights, Action<Rows> arrange,
        Action<Rows, Graphics> paint, Func<string>? note = null, bool warning = false)
    {
        var rows = new Rows();
        page.Arrange = (w, compact) =>
        {
            rows.Width = w;
            rows.Top = compact ? 15 : 24;
            rows.Y = new int[heights.Length + 1];
            rows.Y[0] = rows.Top + (compact ? 30 : 34);
            for (int i = 0; i < heights.Length; i++)
                rows.Y[i + 1] = rows.Y[i] + heights[i] - (compact ? 8 : 0);
            arrange(rows);
            return rows.Y[^1] + (note == null ? 18 : 86);
        };
        page.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = rows.Width, start = rows.Y[0], end = rows.Y[^1];
            LabelAt(g, title, 0, rows.Top, w, 23, 15, true);
            void Card(Rectangle rect, Color bg, Color border)
            {
                rect.Width -= 1;
                var radius = new Size(Px(20), Px(20));
                using var brush = new SolidBrush(bg);
                using var pen = new Pen(border);
                g.FillRoundedRectangle(brush, rect, radius);
                g.DrawRoundedRectangle(pen, rect, radius);
            }
            Card(Box(0, start, w, end - start), Surface, Line);
            for (int i = 1; i < heights.Length; i++) Rule(g, 20, rows.Y[i], w - 40);
            paint(rows, g);
            string hint = note?.Invoke() ?? "";
            if (hint.Length == 0) return;
            bool warn = warning && !_isAdmin;
            Card(Box(0, end + 15, w, 50), Renderer.Hex(warn ? "#2B241B" : "#172532"), Renderer.Hex(warn ? "#493821" : "#273D4E"));
            LabelAt(g, warn ? "!" : "i", 17, end + 25, 20, 30, 16, true, warn ? Warning : Blue, family:"Segoe UI");
            LabelAt(g, hint, 37, end + 25, w - 52, 30, 13, color: warn ? Warning : Renderer.Hex("#B1CFE5"));
        };
    }

    void RowTitle(Graphics g, Rows rows, int i, string title, string? caption = null)
    {
        int middle = rows.Middle(i);
        LabelAt(g, title, 20, middle - (caption == null ? 13 : 24), rows.Width - 324, 26, 14, true);
        if (caption != null) LabelAt(g, caption, 20, middle + 3, rows.Width - 300, 23, 13, color: Muted);
    }

    SettingsButton Toggle(Page page, string name, Func<bool> read, Action<bool> write)
    {
        var button = ButtonFor(page, ButtonKind.Toggle, name, () => { write(!read()); ApplyChanges(); }, bg: Surface);
        _sync.Add(() => button.Selected = read());
        return button;
    }

    void BuildPosition(Page page)
    {
        var screens = Screen.AllScreens;
        var list = new SettingsList("显示屏幕");
        list.Items.Add("跟随前台窗口所在的屏幕");
        for (int i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            list.Items.Add($"屏幕 {i + 1}{(screen.Primary ? "（主屏）" : "")}  {screen.Bounds.Width} × {screen.Bounds.Height}");
        }
        list.SelectionChangeCommitted += (_, _) =>
        {
            _c.Monitor = list.SelectedIndex <= 0 ? "" : screens[list.SelectedIndex - 1].DeviceName;
            ApplyChanges();
        };
        page.Controls.Add(list);
        var buttons = Points.Select((name, i) => ButtonFor(page, ButtonKind.Normal, name, () =>
        {
            _c.Position = i; _c.CustomPos = false; ApplyChanges();
        }, i, Surface)).ToArray();
        var locked = Toggle(page, "锁定位置", () => _c.Locked, v => _c.Locked = v);
        _sync.Add(() =>
        {
            list.SelectedIndex = 1 + Array.FindIndex(screens, s => string.Equals(s.DeviceName, _c.Monitor, StringComparison.OrdinalIgnoreCase));
            for (int i = 0; i < buttons.Length; i++) buttons[i].Selected = !_c.CustomPos && i == _c.Position;
        });

        Section(page, "显示位置", [74, 146, 84], rows =>
        {
            int x = rows.Width - 20;
            Place(list, x - 258, rows.Middle(0) - 17, 258, 36);
            for (int i = 0; i < 9; i++)
                Place(buttons[i], x - 235 + i % 3 * 80, rows.Middle(1) - 55 + i / 3 * 38, 75, 33);
            Place(locked, x - 40, rows.Middle(2) - 13, 40, 26);
        }, (r, g) =>
        {
            RowTitle(g, r, 0, "显示屏幕");
            string position = _c.CustomPos ? $"自定义位置  ·  X {_c.PosX:P0}   Y {_c.PosY:P0}" : Points[_c.Position];
            RowTitle(g, r, 1, "预设位置", "当前为" + position);
            RowTitle(g, r, 2, "锁定位置", _c.Locked ? "已锁定，鼠标点击可穿透悬浮窗。关闭后可拖动。" : "可拖动预览或桌面悬浮窗，调整后请重新锁定。");
        });
    }

    void BuildMetrics(Page page)
    {
        (string Title, (Metric Flag, string Text)[] Items)[] groups =
        [
            ("帧率", [(Metric.Fps, "FPS"), (Metric.FrameTime, "帧时间与曲线"), (Metric.Low1, "1% Low")]),
            ("CPU", [(Metric.CpuLoad, "占用率"), (Metric.CpuTemp, "温度"), (Metric.CpuPower, "功耗")]),
            ("GPU", [(Metric.GpuLoad, "占用率"), (Metric.GpuTemp, "温度"), (Metric.GpuPower, "功耗"),
                     (Metric.Fan, "风扇转速"), (Metric.Vram, "显存")]),
            ("内存", [(Metric.Ram, "内存用量")])
        ];
        var buttons = new List<(SettingsButton Button, int Row, int Column)>();
        for (int i = 0; i < groups.Length; i++)
        {
            int column = 0;
            foreach (var (flag, text) in groups[i].Items)
            {
                var b = ButtonFor(page, ButtonKind.Check, text, () =>
                {
                    _c.Set(flag, !_c.Has(flag)); ApplyChanges();
                }, (int)flag, Surface);
                b.AccessibleName = groups[i].Title + " " + text;
                buttons.Add((b, i, column++));
                _sync.Add(() =>
                {
                    b.Selected = _c.Has(flag);
                    b.Enabled = _c.Style != 2 || flag is Metric.Fps or Metric.GpuTemp;
                });
            }
        }
        Section(page, "监控数据", [62, 62, 94, 62], r =>
        {
            int step = (r.Width - 132) / 3;
            foreach (var (b, row, col) in buttons)
                Place(b, 116 + col % 3 * step, r.Middle(row) - (row == 2 ? 31 : 14) + col / 3 * 34, step - 6, 28);
        }, (r, g) =>
        {
            LabelAt(g, "当前样式 · " + Styles[_c.Style], 170, r.Top, r.Width - 170, 23, 13, color: Muted, right: true);
            for (int i = 0; i < groups.Length; i++)
                LabelAt(g, groups[i].Title, 20, r.Middle(i) - (i == 2 ? 30 : 13), 84, 26, 14, true);
        }, () => _c.Style == 2 ? "极简角标只显示 FPS 和 GPU 温度。其他选择会保留，切换样式后即可查看。"
            : "CPU 温度和功耗需要安装 PawnIO 驱动并以管理员身份运行，否则显示为 --。", true);
    }

    int _capturing = -1;
    readonly SettingsButton[] _keys = new SettingsButton[3];
    Hotkey Binding(int i) => i switch { 0 => _c.ToggleKey, 1 => _c.StyleKey, _ => _c.PositionKey };

    void BuildHotkeys(Page page)
    {
        string[] names = ["显示或隐藏悬浮窗", "循环切换样式", "切换预设位置"];
        var clear = new SettingsButton[3];
        for (int i = 0; i < 3; i++)
        {
            int n = i;
            _keys[n] = ButtonFor(page, ButtonKind.Hotkey, Binding(n).ToString(), () =>
            {
                CancelCapture();
                _capturing = n;
                _keys[n].Selected = true;
                _keys[n].Text = "按下组合键…";
            }, n, Surface);
            _keys[n].AccessibleName = "编辑" + names[n] + "热键";
            _keys[n].LostFocus += (_, _) => { if (_capturing == n) CancelCapture(); };
            clear[n] = ButtonFor(page, ButtonKind.Plain, "清除", () => AssignKey(n, 0, 0), n, Surface);
            clear[n].AccessibleName = "清除" + names[n] + "热键";
            _sync.Add(() => { if (_capturing != n) _keys[n].Text = Binding(n).ToString(); });
        }
        Section(page, "快捷键设置", [81, 81, 81], rows =>
        {
            for (int i = 0; i < 3; i++)
            {
                Place(_keys[i], rows.Width - 322, rows.Middle(i) - 22, 242, 44);
                Place(clear[i], rows.Width - 69, rows.Middle(i) - 17, 53, 34);
            }
        }, (r, g) =>
        {
            for (int i = 0; i < 3; i++) RowTitle(g, r, i, names[i]);
        }, () => "点按键框后输入含 Ctrl、Alt 或 Shift 的组合键。Esc 取消，退格或 Delete 清除。");
    }

    void CancelCapture()
    {
        if (_capturing < 0) return;
        _keys[_capturing].Selected = false;
        _keys[_capturing].Text = Binding(_capturing).ToString();
        _capturing = -1;
    }

    void AssignKey(int index, int mods, int key)
    {
        CancelCapture();
        if (key != 0 && Enumerable.Range(0, 3).Any(i => i != index && Binding(i).Mods == mods && Binding(i).Key == key))
        {
            MessageBox.Show(this, "这个快捷键已用于其他操作，请换一个组合键。", "快捷键冲突", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Binding(index).Mods = mods;
        Binding(index).Key = key;
        _hotkeysChanged();
        SyncControls();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capturing < 0) return base.ProcessCmdKey(ref msg, keyData);
        var code = keyData & Keys.KeyCode;
        if (code == Keys.Escape) { CancelCapture(); return true; }
        if (code is Keys.Delete or Keys.Back && (keyData & Keys.Modifiers) == 0)
        {
            AssignKey(_capturing, 0, 0); return true;
        }
        if (code is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        int mods = ((keyData & Keys.Control) != 0 ? 2 : 0) | ((keyData & Keys.Shift) != 0 ? 4 : 0) |
                   ((keyData & Keys.Alt) != 0 ? 1 : 0);
        if (mods != 0) AssignKey(_capturing, mods, (int)code);
        return true;
    }

    void BuildGeneral(Page page)
    {
        var only = Toggle(page, "仅在全屏游戏时显示", () => _c.OnlyInGames, v => _c.OnlyInGames = v);
        var intervals = new List<int> { 500, 1000, 2000 };
        var list = new SettingsList("刷新间隔");
        list.Items.AddRange(["0.5 秒", "1 秒", "2 秒"]);
        if (!intervals.Contains(_c.IntervalMs))
        {
            intervals.Add(_c.IntervalMs);
            list.Items.Add($"{_c.IntervalMs} 毫秒");
        }
        list.SelectionChangeCommitted += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            _c.IntervalMs = intervals[list.SelectedIndex];
            ApplyChanges();
        };
        page.Controls.Add(list);
        _sync.Add(() => list.SelectedIndex = intervals.IndexOf(_c.IntervalMs));
        var auto = Toggle(page, "开机自动启动", () => _c.AutoStart, v => { if (SetAutoStart(v)) _c.AutoStart = v; });
        Section(page, "运行设置", [85, 85, 85], rows =>
        {
            Place(only, rows.Width - 60, rows.Middle(0) - 13, 40, 26);
            Place(list, rows.Width - 200, rows.Middle(1) - 17, 180, 36);
            Place(auto, rows.Width - 60, rows.Middle(2) - 13, 40, 26);
        }, (r, g) =>
        {
            RowTitle(g, r, 0, "仅在全屏游戏时显示", "关闭后，桌面和窗口模式下也会显示。");
            RowTitle(g, r, 1, "刷新间隔", "间隔越长，采集频率越低。");
            RowTitle(g, r, 2, "开机自动启动", "通过计划任务以管理员身份启动。");
        }, () => FrameSource.FindExe() == null ? "未找到 PresentMon。请将其程序文件放到 tools 子目录后再试。"
            : !_isAdmin ? "当前没有管理员权限，CPU 温度和功耗不可用。可从托盘菜单选择「以管理员身份重启」。"
            : "设置即时生效，关闭窗口时保存。", true);
    }
}
