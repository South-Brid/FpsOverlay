namespace FpsOverlay;

/// <summary>一次刷新的全部读数。null 表示该项暂时读不到，界面显示 "--"。</summary>
sealed class Snapshot
{
    public float? Fps, FrameMs, AvgFps, Low1, Low01;
    public float[] History = [];

    public string CpuName = "", GpuName = "";
    public float? CpuLoad, CpuTemp, CpuPower;
    public float[] Cores = [];
    public float? GpuLoad, GpuTemp, GpuPower, GpuFan;
    public float? VramUsed, VramTotal;   // GB
    public float? RamUsed, RamTotal;     // GB

    public Rectangle Screen;
    public float Scale = 1f;

    public static Snapshot Demo() => new()
    {
        Fps = 144, FrameMs = 6.9f, AvgFps = 138, Low1 = 112, Low01 = 96,
        History = [7, 6.8f, 7.2f, 6.6f, 7, 6.8f, 9.5f, 7, 7.2f, 6.8f, 7, 6.6f, 11.5f, 6.8f, 7, 7.2f, 6.8f, 7],
        CpuName = "AMD Ryzen 7 7800X3D", GpuName = "NVIDIA GeForce RTX 4070 SUPER",
        CpuLoad = 43, CpuTemp = 62, CpuPower = 68,
        Cores = [62, 38, 81, 45, 27, 52, 19, 33],
        GpuLoad = 97, GpuTemp = 71, GpuPower = 186, GpuFan = 1480,
        VramUsed = 7.1f, VramTotal = 12, RamUsed = 12.4f, RamTotal = 32,
        Screen = new Rectangle(0, 0, 800, 450),
    };
}
