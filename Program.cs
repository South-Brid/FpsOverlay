using System.Drawing.Imaging;

namespace FpsOverlay;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // 开发用：FpsOverlay.exe --render-test <目录>，用示例数据把四套样式导出为 PNG
        int rt = Array.IndexOf(args, "--render-test");
        if (rt >= 0 && rt + 1 < args.Length) return RenderTest(args[rt + 1]);

        int ft = Array.IndexOf(args, "--font-test");
        if (ft >= 0 && ft + 1 < args.Length) return FontTest.Run(args[ft + 1], args[(ft + 2)..]);

        // 开发用：FpsOverlay.exe --sensor-test <文件>，读两次传感器并把结果写入文件
        int st = Array.IndexOf(args, "--sensor-test");
        if (st >= 0 && st + 1 < args.Length)
        {
            using var sensors = new Sensors();
            var cfg = new AppSettings { Metrics = 4095 };
            var d = new Snapshot();
            string err = "";
            try { sensors.Open(); } catch (Exception e) { err = e.ToString(); }
            sensors.Fill(d, cfg);
            Thread.Sleep(1000);
            sensors.Fill(d, cfg);
            File.WriteAllText(args[st + 1],
                $"CPU '{d.CpuName}' load={d.CpuLoad} temp={d.CpuTemp} power={d.CpuPower} cores={d.Cores.Length}\n" +
                $"GPU '{d.GpuName}' load={d.GpuLoad} temp={d.GpuTemp} power={d.GpuPower} fan={d.GpuFan} vram={d.VramUsed}/{d.VramTotal}\n" +
                $"RAM {d.RamUsed}/{d.RamTotal}\n{err}");
            return 0;
        }

        // 开发用：FpsOverlay.exe --frames-test <进程ID> <文件>，采集 4 秒该进程的帧数据并写入文件
        int fr = Array.IndexOf(args, "--frames-test");
        if (fr >= 0 && fr + 2 < args.Length)
        {
            using var frames = new FrameSource(diagnostic: true);
            int testPid = int.Parse(args[fr + 1]);
            string testExe = "";
            try { using var tp = System.Diagnostics.Process.GetProcessById(testPid); testExe = tp.ProcessName + ".exe"; } catch { }
            frames.SetTarget(testPid, testExe);
            // 和正式运行一样每秒取一次数：第一次用来选定进程，之后才有平均值和百分位
            var d = new Snapshot();
            int samples = 0;
            for (int i = 0; i < 4; i++)
            {
                frames.EnsureRunning();
                Thread.Sleep(1000);
                d = new Snapshot();
                frames.Fill(d);
                if (d.Fps.HasValue) samples++;
            }
            File.WriteAllText(args[fr + 2],
                $"exe={Path.GetFileName(FrameSource.FindExe())} running={frames.Running} failed={frames.Failed} samples={samples}/4\n" +
                $"fps={d.Fps} frameMs={d.FrameMs} avg={d.AvgFps} low1={d.Low1} low01={d.Low01} history={d.History.Length}");
            return 0;
        }

        // 开发用：FpsOverlay.exe --settings-test <文件>，把配置窗口截图保存
        int ss = Array.IndexOf(args, "--settings-test");
        if (ss >= 0 && ss + 1 < args.Length)
        {
            ApplicationConfiguration.Initialize();
            using var form = new SettingsForm(new AppSettings(), true, () => { }, () => { }, () => { });
            form.Show();
            // 每一页各截一张：<文件名>-0.png … <文件名>-4.png
            for (int page = 0; page < 5; page++)
            {
                form.ShowPage(page);
                Application.DoEvents();
                using var shot = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                shot.Save(Path.ChangeExtension(args[ss + 1], null) + $"-{page}.png", ImageFormat.Png);
            }
            return 0;
        }

        using var mutex = new Mutex(false, "FpsOverlay.SingleInstance");
        bool owned;
        try { owned = mutex.WaitOne(args.Contains("--restart") ? 5000 : 0); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) return 0;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
        return 0;
    }

    static int RenderTest(string dir)
    {
        Directory.CreateDirectory(dir);
        using var renderer = new Renderer();
        var cfg = new AppSettings { Metrics = 4095 };
        var data = Snapshot.Demo();
        foreach (float scale in new[] { 0.7f, 1f, 1.6f, 2f })
        {
            for (int style = 0; style < 4; style++)
            {
                cfg.Style = style;
                var bmp = renderer.Render(data, cfg, scale, out int w, out int h);
                using var canvas = new Bitmap((int)((style == 0 ? 1000 : 800) * scale), (int)(450 * scale), PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(canvas))
                {
                    g.Clear(style == 2 ? Color.FromArgb(0xBF, 0xD9, 0xEE) : Color.FromArgb(0x2A, 0x35, 0x50));
                    int m = (int)(12 * scale);
                    g.DrawImage(bmp, style >= 2 ? canvas.Width - w - m : m, m, w, h);
                }
                canvas.Save(Path.Combine(dir, $"style{style}@{scale:0.0}x.png"), ImageFormat.Png);
                Console.WriteLine($"style {style} @{scale}x: {w}x{h}");
            }
        }

        // 主题总览：每个主题一行，左边详细面板、右边横条和角标，各放在亮暗两种背景上
        using var sheet = new Bitmap(1500, Theme.All.Length * 400, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(sheet))
        {
            for (int t = 0; t < Theme.All.Length; t++)
            {
                int top = t * 400;
                using (var dark = new SolidBrush(Color.FromArgb(0x2A, 0x35, 0x50))) g.FillRectangle(dark, 0, top, 750, 400);
                using (var light = new SolidBrush(Color.FromArgb(0xBF, 0xD9, 0xEE))) g.FillRectangle(light, 750, top, 750, 400);
                cfg.Theme = t;
                for (int half = 0; half < 2; half++)
                {
                    int left = half * 750 + 12;
                    cfg.Style = 3; g.DrawImage(renderer.Render(data, cfg, 1f, out int w, out int h), left, top + 12, w, h);
                    int x2 = left + w + 12;
                    cfg.Style = 2; g.DrawImage(renderer.Render(data, cfg, 1f, out w, out h), x2, top + 12, w, h);
                    cfg.Style = 1; g.DrawImage(renderer.Render(data, cfg, 1f, out w, out h), x2, top + 110, w, h);
                }
                cfg.Style = 0; g.DrawImage(renderer.Render(data, cfg, 1f, out int bw, out int bh), 12, top + 340, bw, bh);
            }
        }
        sheet.Save(Path.Combine(dir, "themes.png"), ImageFormat.Png);
        return 0;
    }
}
