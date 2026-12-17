using System.Diagnostics;
using System.Security.Principal;

namespace FpsOverlay;

/// <summary>
/// 程序主体：托盘图标 + 悬浮窗 + 一个采集线程。没有主窗口。
/// 采集线程按设定间隔取数并投递到界面线程绘制；悬浮窗不该显示时不采集，也不运行 PresentMon。
/// </summary>
sealed class TrayApp : ApplicationContext
{
    static readonly string[] StyleNames = ["A 横条", "B 竖排面板", "C 极简角标", "D 详细面板"];
    const Metric FrameMetrics = Metric.Fps | Metric.FrameTime | Metric.Low1;

    readonly AppSettings _cfg = AppSettings.Load();
    readonly OverlayWindow _overlay = new();
    readonly Renderer _renderer = new();
    readonly Sensors _sensors = new();
    readonly FrameSource _frames = new();
    readonly NotifyIcon _tray;
    readonly SynchronizationContext _ui;
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _worker;
    readonly bool _isAdmin;

    volatile bool _exit, _userHidden, _settingsOpen;
    SettingsForm? _form;
    Snapshot? _last;

    public TrayApp()
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _ui = SynchronizationContext.Current!;
        using (var id = WindowsIdentity.GetCurrent())
            _isAdmin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);

        _tray = new NotifyIcon
        {
            Icon = new Icon(typeof(TrayApp), "App.ico"),
            Text = _isAdmin ? "性能悬浮窗" : "性能悬浮窗（非管理员，CPU 温度和功耗不可用）",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _tray.DoubleClick += (_, _) => OpenSettings();

        _overlay.HotkeyPressed += OnHotkey;
        _overlay.Moved += OnOverlayMoved;
        _overlay.SetInteractive(!_cfg.Locked);
        RegisterHotkeys();

        _worker = new Thread(WorkLoop) { IsBackground = true, Name = "Sampler", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    // ---------- 托盘 ----------

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var toggle = new ToolStripMenuItem("隐藏悬浮窗", null, (_, _) => OnHotkey(1));
        var styles = new ToolStripMenuItem("样式");
        for (int i = 0; i < StyleNames.Length; i++)
        {
            int style = i;
            styles.DropDownItems.Add(new ToolStripMenuItem(StyleNames[i], null, (_, _) => SetStyle(style)));
        }
        var unlock = new ToolStripMenuItem("解锁位置（可拖动）", null, (_, _) => SetLocked(!_cfg.Locked));
        menu.Items.Add(toggle);
        menu.Items.Add(styles);
        menu.Items.Add(unlock);
        menu.Opening += (_, _) => unlock.Checked = !_cfg.Locked;
        menu.Items.Add(new ToolStripMenuItem("设置…", null, (_, _) => OpenSettings()));
        if (!_isAdmin)
            menu.Items.Add(new ToolStripMenuItem("以管理员身份重启", null, (_, _) => RestartElevated()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => Quit()));
        menu.Opening += (_, _) =>
        {
            toggle.Text = _userHidden ? "显示悬浮窗" : "隐藏悬浮窗";
            for (int i = 0; i < styles.DropDownItems.Count; i++)
                ((ToolStripMenuItem)styles.DropDownItems[i]).Checked = i == _cfg.Style;
        };
        return menu;
    }

    void OpenSettings()
    {
        if (_form != null) { _form.Activate(); return; }
        _settingsOpen = true;
        _form = new SettingsForm(_cfg, _isAdmin, Refresh, RegisterHotkeys,
            () => { _frames.ResetFailure(); _wake.Set(); }, () => !_userHidden, () => OnHotkey(1));
        _form.FormClosed += (_, _) =>
        {
            _form?.Dispose();
            _form = null;
            _settingsOpen = false;
            _cfg.Save();
            _wake.Set();
            // 配置窗口用完即弃，把它占过的内存还给系统
            TrimMemory();
        };
        _form.Show();
        _wake.Set();
    }

    /// <summary>压缩托管堆并把不再使用的物理内存还给系统。只在初始化完成、配置窗口关闭这类时机调用。</summary>
    static void TrimMemory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        using var p = Process.GetCurrentProcess();
        Native.SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
    }

    void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = true, Verb = "runas" });
            Quit();
        }
        catch { /* 用户在 UAC 提示里点了取消 */ }
    }

    void Quit()
    {
        _exit = true;
        _wake.Set();
        _worker.Join(3000);
        _frames.Dispose();
        _sensors.Dispose();
        _tray.Visible = false;
        _tray.Icon?.Dispose();
        _tray.Dispose();
        _overlay.Dispose();
        _renderer.Dispose();
        _cfg.Save();
        ExitThread();
    }

    // ---------- 热键与切换 ----------

    readonly (int Mods, int Key)[] _registered = new (int, int)[3];

    void RegisterHotkeys()
    {
        var keys = new[] { _cfg.ToggleKey, _cfg.StyleKey, _cfg.PositionKey };
        // 先全部释放，允许交换按键或从自定义组合恢复为默认值。
        for (int i = 0; i < keys.Length; i++) Native.UnregisterHotKey(_overlay.Handle, i + 1);
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            bool Register(int mods, int code) =>
                Native.RegisterHotKey(_overlay.Handle, i + 1, (uint)mods | 0x4000, (uint)code);
            if (key.Key == 0 || Register(key.Mods, key.Key))
            {
                _registered[i] = (key.Mods, key.Key);
                continue;
            }
            string requested = key.ToString();
            var old = _registered[i];
            bool restored = old.Key != 0 && !keys.Any(k => k != key && k.Key == old.Key && k.Mods == old.Mods)
                && Register(old.Mods, old.Key);
            if (restored) (key.Mods, key.Key) = old;
            else _registered[i] = default;
            _tray.ShowBalloonTip(3500, "无法注册全局热键", requested +
                (restored ? " 不可用，已恢复之前的组合键。" : " 不可用，请在热键设置中更换。"), ToolTipIcon.Warning);
        }
    }

    void OnHotkey(int id)
    {
        switch (id)
        {
            case 1:
                _userHidden = !_userHidden;
                if (_userHidden) _overlay.Hide();
                break;
            case 2: _cfg.Style = (_cfg.Style + 1) % 4; break;
            case 3:
                _cfg.Position = _cfg.CustomPos ? _cfg.Position : (_cfg.Position + 1) % 9;
                _cfg.CustomPos = false;   // 热键在九个预设位置之间循环，同时退出自定义位置
                break;
        }
        _cfg.Save();
        _form?.SyncFromSettings();
        Refresh();
    }

    void SetStyle(int style)
    {
        _cfg.Style = style;
        _cfg.Save();
        _form?.SyncFromSettings();
        Refresh();
    }

    void SetLocked(bool locked)
    {
        _cfg.Locked = locked;
        _cfg.Save();
        _form?.SyncFromSettings();
        Refresh();
    }

    /// <summary>拖动结束：把新位置换算成相对屏幕的比例保存，之后面板变宽或换分辨率仍贴着原来的边。</summary>
    void OnOverlayMoved(int x, int y)
    {
        if (_last == null || _lastW == 0) return;
        var r = _last.Screen;
        _cfg.PosX = r.Width > _lastW ? Math.Clamp((x - r.Left) / (double)(r.Width - _lastW), 0, 1) : 0;
        _cfg.PosY = r.Height > _lastH ? Math.Clamp((y - r.Top) / (double)(r.Height - _lastH), 0, 1) : 0;
        _cfg.CustomPos = true;
        _cfg.Save();
        _form?.SyncFromSettings();
        Refresh();
    }

    int _lastW, _lastH;

    /// <summary>设置变化后立即用上一份读数重画，并唤醒采集线程。</summary>
    void Refresh()
    {
        _overlay.SetInteractive(!_cfg.Locked);
        if (_last != null && _overlay.Visible) Present(_last);
        _wake.Set();
    }

    // ---------- 采集线程 ----------

    void WorkLoop()
    {
        try { _sensors.Open(); } catch { /* 驱动不可用时只是缺少部分读数 */ }

        var cls = new char[64];
        int ticks = 0;
        uint lastPid = 0;
        string lastExe = "";
        while (!_exit)
        {
            // 传感器库初始化会留下大量一次性垃圾；等前几次刷新把代码路径都跑热后回收一次
            if (++ticks == 4) TrimMemory();

            IntPtr fg = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(fg, out uint pid);
            IntPtr mon = Native.MonitorFromWindow(fg, 1 /* 找不到时取主显示器 */);
            var mi = new Native.MONITORINFO { cbSize = 40 };
            Native.GetMonitorInfo(mon, ref mi);
            // 全屏判断始终看前台窗口所在的屏；悬浮窗画在哪块屏则看设置
            bool show = !_userHidden && (!_cfg.OnlyInGames || _settingsOpen || !_cfg.Locked || IsFullscreen(fg, mi.rcMonitor, cls));

            string want = _cfg.Monitor;
            if (want.Length > 0)
            {
                // 指定的屏被拔掉时退回到跟随前台窗口
                foreach (var s in Screen.AllScreens)
                {
                    if (!string.Equals(s.DeviceName, want, StringComparison.OrdinalIgnoreCase)) continue;
                    var b = s.Bounds;
                    mon = Native.MonitorFromPoint(new Native.POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 }, 1);
                    Native.GetMonitorInfo(mon, ref mi);
                    break;
                }
            }
            var screen = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);

            if (show)
            {
                bool wantFrames = _cfg.HasAny(FrameMetrics);
                if (wantFrames && !_frames.Running && !_frames.Failed) _frames.Start();
                else if (!wantFrames && _frames.Running) _frames.Stop();

                var snap = new Snapshot { Screen = screen };
                if (Native.GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 && dpi > 0) snap.Scale = dpi / 96f;
                _sensors.Fill(snap, _cfg);
                if (wantFrames)
                {
                    if (pid != lastPid)
                    {
                        lastPid = pid;
                        lastExe = "";
                        try { using var fp = Process.GetProcessById((int)pid); lastExe = fp.ProcessName + ".exe"; } catch { }
                    }
                    _frames.SetTarget((int)pid, lastExe);
                    _frames.Fill(snap);
                }
                _ui.Post(_ => Present(snap), null);
            }
            else
            {
                if (_frames.Running) _frames.Stop();
                _ui.Post(_ => _overlay.Hide(), null);
            }

            _wake.WaitOne(show ? _cfg.IntervalMs : 1500);
        }
    }

    /// <summary>前台窗口铺满所在显示器（全屏或无边框全屏）且不是桌面，就当作游戏。</summary>
    static bool IsFullscreen(IntPtr hwnd, Native.RECT monitor, char[] buf)
    {
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return false;
        if (r.Left > monitor.Left || r.Top > monitor.Top || r.Right < monitor.Right || r.Bottom < monitor.Bottom) return false;
        int n = Native.GetClassName(hwnd, buf, buf.Length);
        var cls = new ReadOnlySpan<char>(buf, 0, Math.Max(n, 0));
        return !(cls.SequenceEqual("Progman") || cls.SequenceEqual("WorkerW") || cls.SequenceEqual("Shell_TrayWnd"));
    }

    void Present(Snapshot snap)
    {
        if (_exit || _userHidden) return;
        _last = snap;
        float scale = snap.Scale * _cfg.FontScale / 100f;
        var bmp = _renderer.Render(snap, _cfg, scale, out int w, out int h);

        int m = (int)(12 * scale), col = _cfg.Position % 3, row = _cfg.Position / 3;
        var r = snap.Screen;
        int x = col == 0 ? r.Left + m : col == 1 ? r.Left + (r.Width - w) / 2 : r.Right - w - m;
        int y = row == 0 ? r.Top + m : row == 1 ? r.Top + (r.Height - h) / 2 : r.Bottom - h - m;
        if (_cfg.CustomPos)
        {
            x = r.Left + (int)Math.Round(_cfg.PosX * Math.Max(0, r.Width - w));
            y = r.Top + (int)Math.Round(_cfg.PosY * Math.Max(0, r.Height - h));
        }
        _lastW = w; _lastH = h;
        _overlay.Present(bmp, w, h, x, y);
    }
}
