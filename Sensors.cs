using LibreHardwareMonitor.Hardware;

namespace FpsOverlay;

/// <summary>
/// LibreHardwareMonitor 的薄封装。只启用 CPU 和 GPU，传感器引用在打开时绑定一次，
/// 之后每次刷新只调用需要的硬件的 Update()。内存读数直接走系统 API。
/// </summary>
sealed class Sensors : IDisposable
{
    Computer? _pc;
    IHardware? _cpu, _gpu;
    ISensor? _cpuLoad, _cpuTemp, _cpuPower, _gpuLoad, _gpuTemp, _gpuPower, _gpuFan, _vramUsed, _vramTotal;
    ISensor[] _cores = [];
    float[] _coreBuf = [];
    string _cpuName = "", _gpuName = "";

    const Metric CpuMetrics = Metric.CpuLoad | Metric.CpuTemp | Metric.CpuPower;
    const Metric GpuMetrics = Metric.GpuLoad | Metric.GpuTemp | Metric.GpuPower | Metric.Fan | Metric.Vram;

    public void Open()
    {
        var pc = new Computer { IsCpuEnabled = true };
        pc.Open();
        _pc = pc;

        // 库的公开开关只能"启用全部显卡"，会把 Intel 核显、NVIDIA、AMD 三套驱动接口一起加载，
        // 在核显 + 独显的机器上白占约 85 MB。这里先只加载独显那一组，找不到独显再走公开开关。
        var gpus = LoadGpuGroup("NvidiaGroup") ?? LoadGpuGroup("AmdGpuGroup");
        if (gpus == null) pc.IsGpuEnabled = true;

        foreach (var h in pc.Hardware.Concat(gpus ?? []))
        {
            if (h.HardwareType == HardwareType.Cpu) _cpu ??= h;
            else if (h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd) _gpu = _gpu is null || _gpu.HardwareType == HardwareType.GpuIntel ? h : _gpu;
            else if (h.HardwareType == HardwareType.GpuIntel) _gpu ??= h;
        }

        if (_cpu != null)
        {
            _cpu.Update();
            _cpuName = _cpu.Name;
            _cpuLoad = Find(_cpu, SensorType.Load, false, "CPU Total");
            _cpuTemp = Find(_cpu, SensorType.Temperature, true, "Core (Tctl/Tdie)", "CPU Package", "Core Average", "Core Max");
            _cpuPower = Find(_cpu, SensorType.Power, true, "Package", "CPU Package");
            _cores = _cpu.Sensors
                .Where(s => s.SensorType == SensorType.Load && s.Name.StartsWith("CPU Core", StringComparison.OrdinalIgnoreCase))
                .Take(32).ToArray();
            _coreBuf = new float[_cores.Length];
        }

        if (_gpu != null)
        {
            _gpu.Update();
            _gpuName = _gpu.Name;
            _gpuLoad = Find(_gpu, SensorType.Load, false, "GPU Core", "D3D 3D");
            _gpuTemp = Find(_gpu, SensorType.Temperature, true, "GPU Core");
            _gpuPower = Find(_gpu, SensorType.Power, true, "GPU Package", "GPU Power");
            _gpuFan = Find(_gpu, SensorType.Fan, true);
            _vramUsed = Find(_gpu, SensorType.SmallData, false, "GPU Memory Used", "D3D Dedicated Memory Used");
            _vramTotal = Find(_gpu, SensorType.SmallData, false, "GPU Memory Total");
        }
    }

    object? _gpuGroup;

    sealed class NoSettings : ISettings
    {
        public bool Contains(string name) => false;
        public void SetValue(string name, string value) { }
        public string GetValue(string name, string value) => value;
        public void Remove(string name) { }
    }

    /// <summary>
    /// 通过反射单独创建库内部的某一组显卡（类型是 internal 的）。依赖库的内部结构，
    /// 所以任何一步失败都返回 null，由调用方退回公开接口；升级库版本后需要复查这里。
    /// </summary>
    IReadOnlyList<IHardware>? LoadGpuGroup(string typeName)
    {
        object? group = null;
        try
        {
            var type = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu." + typeName);
            if (type == null) return null;
            group = Activator.CreateInstance(type,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, [new NoSettings()], null);
            if (group != null && type.GetProperty("Hardware")?.GetValue(group) is IReadOnlyList<IHardware> { Count: > 0 } list)
            {
                _gpuGroup = group;
                return list;
            }
        }
        catch { /* 没有对应厂商的驱动时构造会失败 */ }
        CloseGroup(group);
        return null;
    }

    static void CloseGroup(object? group)
    {
        try { group?.GetType().GetMethod("Close")?.Invoke(group, null); } catch { }
    }

    static ISensor? Find(IHardware h, SensorType type, bool anyFallback, params string[] names)
    {
        foreach (var name in names)
            foreach (var s in h.Sensors)
                if (s.SensorType == type && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                    return s;
        if (anyFallback)
            foreach (var s in h.Sensors)
                if (s.SensorType == type)
                    return s;
        return null;
    }

    public void Fill(Snapshot d, AppSettings cfg)
    {
        d.CpuName = _cpuName;
        d.GpuName = _gpuName;

        if (_cpu != null && cfg.HasAny(CpuMetrics))
        {
            try { _cpu.Update(); } catch { }
            d.CpuLoad = _cpuLoad?.Value;
            d.CpuTemp = _cpuTemp?.Value;
            d.CpuPower = _cpuPower?.Value;
            for (int i = 0; i < _cores.Length; i++) _coreBuf[i] = _cores[i].Value ?? 0;
            d.Cores = _coreBuf;
        }

        if (_gpu != null && cfg.HasAny(GpuMetrics))
        {
            try { _gpu.Update(); } catch { }
            d.GpuLoad = _gpuLoad?.Value;
            d.GpuTemp = _gpuTemp?.Value;
            d.GpuPower = _gpuPower?.Value;
            d.GpuFan = _gpuFan?.Value;
            d.VramUsed = _vramUsed?.Value / 1024f;
            d.VramTotal = _vramTotal?.Value / 1024f;
        }

        if (cfg.Has(Metric.Ram))
        {
            var ms = new Native.MEMORYSTATUSEX { dwLength = 64 };
            if (Native.GlobalMemoryStatusEx(ref ms))
            {
                const float GB = 1024f * 1024f * 1024f;
                d.RamTotal = ms.ullTotalPhys / GB;
                d.RamUsed = (ms.ullTotalPhys - ms.ullAvailPhys) / GB;
            }
        }
    }

    public void Dispose()
    {
        CloseGroup(_gpuGroup);
        _gpuGroup = null;
        try { _pc?.Close(); } catch { }
        _pc = null;
    }
}
