using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace FpsOverlay;

/// <summary>开发用：把候选字体按悬浮窗的真实字号和渲染方式画成对照表，放大 3 倍保存，便于逐像素比较。</summary>
static class FontTest
{
    static readonly Color Panel = Color.FromArgb(16, 19, 25), Fg = Color.FromArgb(0xF2, 0xF4, 0xF7),
        Muted = Color.FromArgb(0xB4, 0xBC, 0xC8), Accent = Color.FromArgb(0x7C, 0xF2, 0x9A);

    public static int Run(string dir, string[] extra)
    {
        Directory.CreateDirectory(dir);
        string[] numeric = ["Cascadia Mono", "Consolas", "JetBrains Mono", "Bahnschrift", "Segoe UI",
            "Segoe UI Variable Text", "Segoe UI Variable Small", "Tahoma", "Verdana", "Microsoft YaHei UI"];
        string[] cjk = ["Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans SC", "Segoe UI"];
        if (extra.Length > 0) numeric = extra;

        // 数字是否等宽：数值跳动时等宽数字不会让布局左右抖动
        using (var bmp = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(bmp))
        {
            var lines = new List<string>();
            foreach (var name in numeric)
            {
                using var f = new Font(name, 13, GraphicsUnit.Pixel);
                float a = g.MeasureString("1111", f, PointF.Empty, StringFormat.GenericTypographic).Width;
                float b = g.MeasureString("0000", f, PointF.Empty, StringFormat.GenericTypographic).Width;
                lines.Add($"{name} -> resolved '{f.Name}'  1111={a:0.0}  0000={b:0.0}  tabular={(Math.Abs(a - b) < 0.2f)}");
            }
            File.WriteAllLines(Path.Combine(dir, "widths.txt"), lines);
        }

        Sheet(Path.Combine(dir, "numeric.png"), numeric, "144  6.9 ms  43%  62°C  97%  71°C  12.4 / 32 GB  1480 RPM", 13, 4);
        Sheet(Path.Combine(dir, "cjk.png"), cjk, "帧时间 帧率 平均 内存 显存 风扇 CPU GPU FPS 1% 0.1%", 11, 4);
        Sheet(Path.Combine(dir, "big.png"), numeric, "144", 36, 4, bold: true);
        return 0;
    }

    static void Sheet(string file, string[] fonts, string sample, float px, int contrast, bool bold = false)
    {
        var hints = new[] { TextRenderingHint.AntiAliasGridFit, TextRenderingHint.AntiAlias };
        int rowH = (int)(px * 1.5f) + 6, w = bold ? 300 : 500, h = fonts.Length * hints.Length * rowH + 8;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Panel);
            using var tag = new Font("Segoe UI", 9, GraphicsUnit.Pixel);
            using var fg = new SolidBrush(bold ? Accent : Fg);
            using var muted = new SolidBrush(Muted);
            int y = 4;
            foreach (var name in fonts)
            {
                foreach (var hint in hints)
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.DrawString($"{name} / {(hint == TextRenderingHint.AntiAliasGridFit ? "GridFit" : "AA")}", tag, muted, 4, y + rowH / 2 - 6);
                    g.TextRenderingHint = hint;
                    g.TextContrast = contrast;
                    using var f = new Font(name, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                    g.DrawString(sample, f, fg, 170, y + 2, StringFormat.GenericTypographic);
                    y += rowH;
                }
            }
        }
        using var big = new Bitmap(w * 3, h * 3, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, 0, 0, w * 3, h * 3);
        }
        big.Save(file, ImageFormat.Png);
    }
}
