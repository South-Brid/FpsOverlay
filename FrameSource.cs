using System.Diagnostics;
using System.Globalization;

namespace FpsOverlay;

/// <summary>
/// 以子进程方式运行 PresentMon（ETW，不注入游戏，与显卡厂商无关），从标准输出读取每一帧的 CSV 行。
///
/// 帧数据归属到哪个进程，按以下优先级每个刷新周期重新判断一次：
///   1. 前台窗口所属进程本身在出帧（绝大多数游戏）；
///   2. 与前台进程同名的其他进程在出帧（Chromium/Electron 类程序由渲染子进程出帧）；
///   3. 前台是 UWP 外壳（ApplicationFrameHost）时，取出帧最多的进程；
///   4. 以上都没有时，取桌面合成器 dwm 的帧率，也就是"桌面帧率"。
///
/// PresentMon.exe 需放在程序目录或 tools 子目录。
/// </summary>
sealed class FrameSource : IDisposable
{
    const int RingSize = 2048, HistorySize = 90;

    sealed class Acc { public int Count; public double Ms; public bool Family; }

    readonly object _lock = new();
    readonly Dictionary<int, Acc> _tick = new();     // 本刷新周期内各进程的帧数与帧时间总和
    readonly float[] _ring = new float[RingSize];    // 当前选中进程的近期帧时间，用于平均值、百分位和曲线
    readonly float[] _sorted = new float[RingSize];
    int _count, _head;
    int _targetPid, _chosenPid, _dwmPid;
    string _targetExe = "";
    bool _targetIsShell;
    long _lastFrameTicks;
    Process? _proc;
    IntPtr _job;

    /// <summary>启动失败或缺少可执行文件后置位，避免每秒反复重试。</summary>
    public bool Failed { get; private set; }
    public bool Running => _proc is { HasExited: false };

    public static string? FindExe()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "tools") })
        {
            if (!Directory.Exists(dir)) continue;
            var hit = Directory.EnumerateFiles(dir, "PresentMon*.exe").FirstOrDefault();
            if (hit != null) return hit;
        }
        return null;
    }

    public void Start()
    {
        var exe = FindExe();
        if (exe == null) { Failed = true; return; }
        try
        {
            try
            {
                var dwm = Process.GetProcessesByName("dwm");
                if (dwm.Length > 0) _dwmPid = dwm[0].Id;
                foreach (var p in dwm) p.Dispose();
            }
            catch { }

            var psi = new ProcessStartInfo(exe,
                // 只需要帧间隔，关掉输入和 GPU 追踪以减少 ETW 事件。显示追踪必须保留，否则收不到 dwm 的帧。
                "--output_stdout --no_console_stats --stop_existing_session --session_name FpsOverlaySession " +
                "--no_track_input --no_track_gpu")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            var proc = Process.Start(psi);
            if (proc == null) { Failed = true; return; }
            // 绑到作业对象上：主程序即使被强制结束，PresentMon 也会被系统一并结束，不会留在后台空跑
            if (_job == IntPtr.Zero) _job = Native.CreateKillOnCloseJob();
            if (_job != IntPtr.Zero) Native.AssignProcessToJobObject(_job, proc.Handle);
            _proc = proc;
            new Thread(() => ReadLoop(proc)) { IsBackground = true, Name = "PresentMon reader" }.Start();
        }
        catch { Failed = true; }
    }

    public void Stop()
    {
        var p = _proc;
        _proc = null;
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(true); } catch { }
        p.Dispose();
        lock (_lock) { _tick.Clear(); _chosenPid = 0; _count = _head = 0; }
    }

    public void ResetFailure() => Failed = false;

    /// <summary>设置前台进程。exeName 形如 "game.exe"，取不到时传空串。</summary>
    public void SetTarget(int pid, string exeName)
    {
        lock (_lock)
        {
            if (pid == _targetPid) return;
            _targetPid = pid;
            _targetExe = exeName;
            _targetIsShell = exeName.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
            foreach (var a in _tick.Values) a.Family = false;
        }
    }

    void ReadLoop(Process proc)
    {
        try
        {
            var reader = proc.StandardOutput;
            var header = reader.ReadLine();
            if (header == null) { Failed = true; return; }
            var cols = header.Split(',');
            int appCol = Array.FindIndex(cols, c => c.Trim().Equals("Application", StringComparison.OrdinalIgnoreCase));
            int pidCol = Array.FindIndex(cols, c => c.Trim().Equals("ProcessID", StringComparison.OrdinalIgnoreCase));
            int msCol = -1;
            foreach (var name in new[] { "MsBetweenPresents", "FrameTime", "MsBetweenAppStart" })
            {
                msCol = Array.FindIndex(cols, c => c.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
                if (msCol >= 0) break;
            }
            if (pidCol < 0 || msCol < 0) { Failed = true; return; }

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var span = line.AsSpan();
                if (!TryField(span, pidCol, out var pidText) || !int.TryParse(pidText, out int pid)) continue;
                if (!TryField(span, msCol, out var msText) ||
                    !float.TryParse(msText, NumberStyles.Float, CultureInfo.InvariantCulture, out float ms) ||
                    ms <= 0 || ms > 5000) continue;
                ReadOnlySpan<char> app = default;
                if (appCol >= 0) TryField(span, appCol, out app);

                lock (_lock)
                {
                    if (!_tick.TryGetValue(pid, out var acc))
                    {
                        if (_tick.Count > 64) _tick.Clear();
                        _tick[pid] = acc = new Acc();
                    }
                    acc.Count++;
                    acc.Ms += ms;
                    if (_targetExe.Length > 0 && pid != _targetPid && app.Equals(_targetExe, StringComparison.OrdinalIgnoreCase))
                        acc.Family = true;

                    if (pid == _chosenPid)
                    {
                        _ring[_head] = ms;
                        _head = (_head + 1) % RingSize;
                        if (_count < RingSize) _count++;
                        _lastFrameTicks = Environment.TickCount64;
                    }
                }
            }
        }
        catch { /* 子进程被结束时读取会抛异常，正常退出即可 */ }
    }

    static bool TryField(ReadOnlySpan<char> line, int index, out ReadOnlySpan<char> field)
    {
        for (int i = 0; ; i++)
        {
            int comma = line.IndexOf(',');
            if (i == index)
            {
                field = (comma < 0 ? line : line[..comma]).Trim();
                return true;
            }
            if (comma < 0) { field = default; return false; }
            line = line[(comma + 1)..];
        }
    }

    /// <summary>按类说明里的优先级，从本周期出过帧的进程里选一个。返回 0 表示本周期没有可用的进程。</summary>
    int Choose()
    {
        if (_tick.TryGetValue(_targetPid, out var t) && t.Count > 0) return _targetPid;

        int best = 0, bestCount = 0;
        foreach (var (pid, a) in _tick)
            if (a.Family && a.Count > bestCount) { best = pid; bestCount = a.Count; }
        if (best != 0) return best;

        if (_targetIsShell)
        {
            foreach (var (pid, a) in _tick)
                if (pid != _dwmPid && a.Count > bestCount) { best = pid; bestCount = a.Count; }
            if (best != 0) return best;
        }

        if (_dwmPid != 0 && _tick.TryGetValue(_dwmPid, out var d) && d.Count > 0) return _dwmPid;
        return 0;
    }

    public void Fill(Snapshot d)
    {
        lock (_lock)
        {
            int pick = Choose();
            if (pick != 0 && pick != _chosenPid)
            {
                _chosenPid = pick;
                _count = _head = 0;          // 换了进程，历史统计重新开始
                _lastFrameTicks = Environment.TickCount64;
            }

            // 当前帧率直接用本周期的帧数和帧时间总和算，换进程的那一刻也立即有读数
            if (_chosenPid != 0 && _tick.TryGetValue(_chosenPid, out var cur) && cur.Count > 0)
            {
                d.FrameMs = (float)(cur.Ms / cur.Count);
                d.Fps = 1000f / d.FrameMs.Value;
            }
            else if (_count > 0 && Environment.TickCount64 - _lastFrameTicks <= 2000)
            {
                d.FrameMs = _ring[(_head - 1 + RingSize) % RingSize];
                d.Fps = 1000f / d.FrameMs.Value;
            }

            foreach (var a in _tick.Values) { a.Count = 0; a.Ms = 0; }

            if (d.Fps == null || _count == 0) return;

            double sum = 0;
            for (int i = 0; i < _count; i++)
            {
                float v = _ring[(_head - 1 - i + RingSize * 2) % RingSize];
                _sorted[i] = v;
                sum += v;
            }
            Array.Sort(_sorted, 0, _count);
            d.AvgFps = (float)(1000.0 / (sum / _count));
            d.Low1 = 1000f / _sorted[Math.Min(_count - 1, (int)(_count * 0.99))];
            d.Low01 = 1000f / _sorted[Math.Min(_count - 1, (int)(_count * 0.999))];

            int n = Math.Min(_count, HistorySize);
            var hist = new float[n];
            for (int i = 0; i < n; i++)
                hist[i] = _ring[(_head - n + i + RingSize * 2) % RingSize];
            d.History = hist;
        }
    }

    public void Dispose() => Stop();
}
