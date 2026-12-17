using System.Text.Json;

namespace FpsOverlay;

[Flags]
enum Metric
{
    Fps = 1, FrameTime = 2, Low1 = 4,
    CpuLoad = 8, CpuTemp = 16, CpuPower = 32,
    GpuLoad = 64, GpuTemp = 128, GpuPower = 256,
    Fan = 512, Ram = 1024, Vram = 2048,
}

sealed class Hotkey
{
    public int Mods { get; set; }   // 1=Alt 2=Ctrl 4=Shift
    public int Key { get; set; }

    public override string ToString()
    {
        var parts = new List<string>(4);
        if ((Mods & 2) != 0) parts.Add("Ctrl");
        if ((Mods & 4) != 0) parts.Add("Shift");
        if ((Mods & 1) != 0) parts.Add("Alt");
        if (Key == 0) return "未设置";
        parts.Add(((Keys)Key).ToString());
        return string.Join(" + ", parts);
    }
}

sealed class AppSettings
{
    public int Style { get; set; } = 1;             // 0 横条 1 竖排面板 2 极简角标 3 详细面板
    public int Position { get; set; } = 0;          // 0..8，九宫格，行优先
    /// <summary>true 时使用拖动得到的自定义位置，忽略九宫格预设。</summary>
    public bool CustomPos { get; set; }
    /// <summary>自定义位置，按"屏幕宽高减去悬浮窗宽高"的比例保存（0..1），换分辨率或面板变宽后仍贴着原来的边。</summary>
    public double PosX { get; set; }
    public double PosY { get; set; }
    /// <summary>固定显示在哪块屏（设备名，如 \\.\DISPLAY1）；空 = 跟随前台窗口所在的屏。</summary>
    public string Monitor { get; set; } = "";
    /// <summary>锁定时鼠标穿透；解锁时可以拖动。</summary>
    public bool Locked { get; set; } = true;
    /// <summary>主题配色，Theme.All 的下标。</summary>
    public int Theme { get; set; }
    /// <summary>强调色；空 = 跟随主题自带的强调色。</summary>
    public string Accent { get; set; } = "";
    public int Opacity { get; set; } = 80;          // 40..100
    public int FontScale { get; set; } = 100;       // 整体缩放百分比，60..250，叠加在显示器 DPI 缩放之上
    public int Metrics { get; set; } = (int)(Metric.Fps | Metric.FrameTime | Metric.Low1 | Metric.CpuLoad |
        Metric.CpuTemp | Metric.GpuLoad | Metric.GpuTemp | Metric.Ram | Metric.Vram);
    public Hotkey ToggleKey { get; set; } = new() { Mods = 6, Key = (int)Keys.O };
    public Hotkey StyleKey { get; set; } = new() { Mods = 6, Key = (int)Keys.S };
    public Hotkey PositionKey { get; set; } = new() { Mods = 6, Key = (int)Keys.P };
    public bool AutoStart { get; set; }
    /// <summary>只在前台是全屏窗口时显示。默认关闭：程序开着就应该看得到悬浮窗。</summary>
    public bool OnlyInGames { get; set; }
    public int IntervalMs { get; set; } = 1000;

    public bool Has(Metric m) => (Metrics & (int)m) != 0;
    public bool HasAny(Metric m) => (Metrics & (int)m) != 0;
    public void Set(Metric m, bool on) => Metrics = on ? Metrics | (int)m : Metrics & ~(int)m;

    static string FilePath => Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    s.Accent ??= "";
                    s.Monitor ??= "";
                    s.ToggleKey ??= new AppSettings().ToggleKey;
                    s.StyleKey ??= new AppSettings().StyleKey;
                    s.PositionKey ??= new AppSettings().PositionKey;
                    s.Style = Math.Clamp(s.Style, 0, 3);
                    s.Theme = Math.Clamp(s.Theme, 0, FpsOverlay.Theme.All.Length - 1);
                    s.Position = Math.Clamp(s.Position, 0, 8);
                    s.Opacity = Math.Clamp(s.Opacity, 40, 100);
                    s.FontScale = Math.Clamp(s.FontScale, 60, 250);
                    s.PosX = Math.Clamp(s.PosX, 0, 1);
                    s.PosY = Math.Clamp(s.PosY, 0, 1);
                    s.IntervalMs = Math.Clamp(s.IntervalMs, 250, 5000);
                    return s;
                }
            }
        }
        catch { /* 配置损坏时回退到默认值 */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 目录不可写时忽略 */ }
    }
}
