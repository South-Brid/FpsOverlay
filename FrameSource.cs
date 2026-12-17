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
    // 同名 ETW 会话的启动和清理不能并行。等待子进程时不占用读数锁。
    readonly object _lifecycle = new();
    readonly Dictionary<int, Acc> _tick = new();     // 本刷新周期内各进程的帧数与帧时间总和
    readonly float[] _ring = new float[RingSize];    // 当前选中进程的近期帧时间，用于平均值、百分位和曲线
    readonly float[] _sorted = new float[RingSize];
    int _count, _head;
    int _targetPid, _chosenPid, _dwmPid;
    string _targetExe = "";
    bool _targetIsShell;
    long _lastFrameTicks, _lastRowTicks, _retryAt;
    int _failures;
    Process? _proc;
    Microsoft.Win32.SafeHandles.SafeFileHandle? _job;
    bool _disposed;
    readonly string _session;

    public FrameSource(bool diagnostic = false)
    {
        // 命令行自测不能抢占正在运行的悬浮窗会话。
        _session = diagnostic ? $"FpsOverlayTest-{Environment.ProcessId}" : "FpsOverlaySession";
    }

    public bool Failed { get { lock (_lock) return Environment.TickCount64 < _retryAt; } }
    public bool Running { get { lock (_lock) return _proc != null; } }

    // 持续失败时逐步退避；第一条有效数据到达后才重置，防止反复空启动。
    void ScheduleRetry()
    {
        _failures = Math.Min(_failures + 1, 5);
        _retryAt = Environment.TickCount64 + Math.Min(30000, 1000 << _failures);
    }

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

    // 仅在需要帧率时由采集线程调用。判断整条数据流，不能把游戏静止当成采集器卡死。
    public void EnsureRunning()
    {
        lock (_lifecycle)
        {
            if (_disposed || Failed) return;
            if (_proc == null) { Launch(); return; }
            lock (_lock)
            {
                if (Environment.TickCount64 - _lastRowTicks < 30000) return;
            }
            EndCapture(_proc, failed: true);
        }
    }

    public void Start() => EnsureRunning();

    void Launch()
    {
        Process? proc = null;
        try
        {
            var exe = FindExe();
            if (exe == null) { lock (_lock) ScheduleRetry(); return; }
            try
            {
                var dwm = Process.GetProcessesByName("dwm");
                if (dwm.Length > 0) _dwmPid = dwm[0].Id;
                foreach (var p in dwm) p.Dispose();
            }
            catch { }

            var psi = new ProcessStartInfo(exe,
                // 只需要帧间隔，关掉输入和 GPU 追踪以减少 ETW 事件。显示追踪必须保留，否则收不到 dwm 的帧。
                $"--output_stdout --no_console_stats --stop_existing_session --session_name {_session} " +
                "--no_track_input --no_track_gpu")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            proc = Process.Start(psi) ?? throw new InvalidOperationException("PresentMon 启动失败");
            lock (_lock)
            {
                _proc = proc;
                _lastRowTicks = Environment.TickCount64;
            }
            proc.BeginErrorReadLine(); // 持续排空诊断流，不让警告填满管道阻塞帧数据。
            // 绑到作业对象上：主程序即使被强制结束，PresentMon 也会被系统一并结束，不会留在后台空跑
            _job ??= new(Native.CreateKillOnCloseJob(), ownsHandle: true);
            if (!_job.IsInvalid) Native.AssignProcessToJobObject(_job.DangerousGetHandle(), proc.Handle);
            new Thread(() => ReadLoop(proc)) { IsBackground = true, Name = "PresentMon reader" }.Start();
        }
        catch
        {
            if (proc != null) EndCapture(proc, failed: true);
            else lock (_lock) ScheduleRetry();
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            if (_proc != null) EndCapture(_proc, failed: false);
        }
    }

    void EndCapture(Process proc, bool failed)
    {
        lock (_lock)
        {
            // 先解绑，再关闭管道。旧线程的 EOF 不能将新采集标记为失败。
            if (_proc != proc) return;
            _proc = null;
            _tick.Clear();
            _chosenPid = _count = _head = 0;
            _lastFrameTicks = 0;
            if (failed) ScheduleRetry();
        }
        try
        {
            // 即使进程已经崩溃，其命名 ETW 会话仍可能存在。
            using var stop = Process.Start(new ProcessStartInfo(proc.StartInfo.FileName,
                $"--session_name {_session} --terminate_existing_session")
                { UseShellExecute = false, CreateNoWindow = true });
            if (stop != null && !stop.WaitForExit(800)) { stop.Kill(); stop.WaitForExit(200); }
            if (!proc.HasExited) proc.WaitForExit(500);
        }
        catch { /* 工具被移除等情况下仍需清理本次创建的进程。 */ }
        finally
        {
            try { if (!proc.HasExited) { proc.Kill(); proc.WaitForExit(500); } } catch { }
            proc.Dispose();
        }
    }

    public void ResetFailure()
    {
        lock (_lock) { _retryAt = 0; _failures = 0; }
    }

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
            int appCol = -1, pidCol = -1, msCol = -1;
            // 某些版本可能在 CSV 表头前输出诊断信息。
            for (int i = 0; i < 16 && reader.ReadLine() is string header; i++)
            {
                var cols = header.Split(',');
                int Find(string name) => Array.FindIndex(cols, c => c.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
                pidCol = Find("ProcessID");
                if (pidCol < 0) continue;
                appCol = Find("Application");
                msCol = Find("MsBetweenPresents");
                if (msCol < 0) msCol = Find("FrameTime");
                if (msCol < 0) msCol = Find("MsBetweenAppStart");
                if (msCol >= 0) break;
            }
            if (pidCol < 0 || msCol < 0) return;

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var span = line.AsSpan();
                if (!TryField(span, pidCol, out var pidText) || !int.TryParse(pidText, out int pid)) continue;
                if (!TryField(span, msCol, out var msText) ||
                    !float.TryParse(msText, NumberStyles.Float, CultureInfo.InvariantCulture, out float ms) ||
                    !float.IsFinite(ms) || ms <= 0 || ms > 5000) continue;
                ReadOnlySpan<char> app = default;
                if (appCol >= 0) TryField(span, appCol, out app);

                lock (_lock)
                {
                    if (_proc != proc) continue;
                    _lastRowTicks = Environment.TickCount64;
                    _failures = 0;
                    _retryAt = 0;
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
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        finally { lock (_lifecycle) EndCapture(proc, failed: true); }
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

    public void Dispose()
    {
        lock (_lifecycle)
        {
            _disposed = true;
            Stop();
            _job?.Dispose();
        }
    }
}
