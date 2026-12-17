using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace FpsOverlay;

/// <summary>
/// 把一次读数画成悬浮窗位图。四套样式共用同一组字体、画刷和布局辅助方法。
/// 所有布局以 96 DPI 下的逻辑像素书写，绘制时统一乘以缩放系数。
/// 每个样式的布局函数跑两遍：第一遍 _g 为空只量尺寸，第二遍真正绘制。
/// </summary>
sealed class Renderer : IDisposable
{
    // 当前主题的颜色，每次 Render 开头按设置里的主题填入（只有界面线程在用）
    static Color TextC, Muted, Dim, Warn, Hot, BgC, Tint;
    static int _theme = -1;

    static void ApplyTheme(int index)
    {
        if (index == _theme) return;
        _theme = index;
        var t = Theme.Get(index);
        TextC = Hex(t.Text); Muted = Hex(t.Muted); Dim = Hex(t.Dim); Warn = Hex(t.Warn); Hot = Hex(t.Hot);
        BgC = Hex(t.Bg); Tint = Hex(t.Tint);
    }

    readonly record struct Run(string Text, Font Font, Color Color, float Gap);

    readonly Bitmap _measureBmp = new(1, 1);
    readonly Graphics _mg;
    readonly StringFormat _fmt;
    readonly FontFamily _mono, _ui;
    readonly Dictionary<int, SolidBrush> _brushes = new();
    readonly List<Run> _runs = new();
    readonly List<(string Text, Color Color, Font Font)> _vals = new();

    Font _barValue = null!, _barFps = null!, _num12 = null!, _lbl11 = null!, _lbl12 = null!,
        _fps15B = null!, _big30B = null!, _big36B = null!;
    Bitmap? _bmp;
    Graphics? _g;
    float _s = -1;
    Color _accent;
    bool _outlineAccent;
    bool _any, _div;

    public Renderer()
    {
        _mg = Graphics.FromImage(_measureBmp);
        _mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        _fmt = new StringFormat(StringFormat.GenericTypographic);
        _fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        // 字体是按真实字号、真实渲染方式逐个对比后选定的（见 FontTest.cs）：
        // 数值用 Bahnschrift（DIN 风格，笔画粗、小字号下最清楚），标签用微软雅黑 UI（11px 下中文最清晰）。
        // 两者都随 Windows 10/11 自带，不需要随程序分发字体文件。
        _mono = Family("Bahnschrift SemiBold", "Segoe UI Semibold", "Segoe UI");
        _monoBold = Family("Bahnschrift", "Segoe UI");
        _ui = Family("Microsoft YaHei UI", "Segoe UI");
    }

    readonly FontFamily _monoBold;
    readonly Dictionary<(Font, char), float> _charW = new();
    readonly Dictionary<Font, float> _digitW = new();
    readonly Dictionary<(Font, string), float> _barBaselines = new();
    static readonly string[] Ascii = Enumerable.Range(0, 256).Select(i => ((char)i).ToString()).ToArray();

    float CharW(char ch, Font f)
    {
        if (!_charW.TryGetValue((f, ch), out float w)) _charW[(f, ch)] = w = W(Str(ch), f);
        return w;
    }

    static string Str(char ch) => ch < 256 ? Ascii[ch] : ch.ToString();

    float DigitW(Font f)
    {
        if (!_digitW.TryGetValue(f, out float w))
        {
            for (char d = '0'; d <= '9'; d++) w = Math.Max(w, CharW(d, f));
            _digitW[f] = w;
        }
        return w;
    }

    /// <summary>
    /// 等宽数字绘制：Bahnschrift 的数字不等宽（1 比 0 窄），直接画的话数值一跳整行都会左右抖。
    /// 这里把每个数字放进同样宽的格子里居中，其余字符照常排。
    /// </summary>
    float TTab(string t, Font f, Color c, float x, float baseline)
    {
        float dw = DigitW(f), cx = x;
        foreach (char ch in t)
        {
            float w = CharW(ch, f);
            if (ch is >= '0' and <= '9')
            {
                if (_g != null) T(Str(ch), f, c, cx + (dw - w) / 2, baseline);
                cx += dw;
            }
            else
            {
                if (_g != null && ch != ' ') T(Str(ch), f, c, cx, baseline);
                cx += w;
            }
        }
        return cx - x;
    }

    static FontFamily Family(params string[] names)
    {
        foreach (var n in names)
        {
            try { return new FontFamily(n); } catch (ArgumentException) { }
        }
        return FontFamily.GenericSansSerif;
    }

    public static Color Hex(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); } catch { return Color.White; }
    }

    void MakeFonts(float s)
    {
        DisposeFonts();
        _s = s;
        Font F(FontFamily f, float px, FontStyle st = FontStyle.Regular) => new(f, px * s, st, GraphicsUnit.Pixel);
        _charW.Clear(); _digitW.Clear(); _barBaselines.Clear();
        _barValue = F(_monoBold, 14, FontStyle.Bold); _barFps = F(_monoBold, 23, FontStyle.Bold); _num12 = F(_mono, 12);
        _lbl11 = F(_ui, 11); _lbl12 = F(_ui, 12);
        _fps15B = F(_monoBold, 15, FontStyle.Bold); _big30B = F(_monoBold, 30, FontStyle.Bold); _big36B = F(_monoBold, 36, FontStyle.Bold);
    }

    void DisposeFonts()
    {
        foreach (var f in new[] { _barValue, _barFps, _num12, _lbl11, _lbl12, _fps15B, _big30B, _big36B }) f?.Dispose();
    }

    public Bitmap Render(Snapshot d, AppSettings cfg, float scale, out int w, out int h)
    {
        if (scale != _s) MakeFonts(scale);
        ApplyTheme(cfg.Theme);
        _accent = Hex(cfg.Accent.Length > 0 ? cfg.Accent : Theme.Get(cfg.Theme).Accent);   // 空 = 跟随主题

        _outlineAccent = cfg.Accent.Length != 0 && Math.Abs(Brightness(_accent) - Brightness(BgC)) < 110;
        static int Brightness(Color color) => (299 * color.R + 587 * color.G + 114 * color.B) / 1000;

        // 先按最小宽度量一遍，得到内容实际需要的宽度；面板（样式 B、D）据此撑宽，保证边框始终包住内容
        _g = null;
        _pw = 0; _need = 0;
        var size = Layout(d, cfg);
        if (cfg.Style is 1 or 3)
        {
            // 撑宽后不再随数值变短而缩回去，否则数值一跳边框就跟着抖；换样式、显示项或字号时重新计算
            var key = (cfg.Style, cfg.Metrics, _s);
            if (key != _stickyKey) { _stickyKey = key; _stickyW = 0; }
            _pw = _stickyW = Math.Max(_stickyW, MathF.Ceiling(_need) + 24);
            size = Layout(d, cfg);
        }
        w = Math.Max(1, (int)MathF.Ceiling(size.Width * _s));
        h = Math.Max(1, (int)MathF.Ceiling(size.Height * _s));

        if (_bmp == null || _bmp.Width != w || _bmp.Height != h)
        {
            _bmp?.Dispose();
            _bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        }

        using var g = Graphics.FromImage(_bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        float radius = (cfg.Style is 1 or 3 ? 8 : cfg.Style == 0 ? 10 : 5) * _s;
        using (var path = Rounded(0, 0, w, h, radius))
            g.FillPath(Brush(Color.FromArgb(cfg.Opacity * 255 / 100, BgC)), path);

        _g = g;
        Layout(d, cfg);
        _g = null;

        if (!cfg.Locked)
        {
            // 解锁状态：画一圈强调色边框，提示现在可以拖动、并且会拦截鼠标
            float t = Math.Max(2f, 2f * _s);
            using var path = Rounded(t / 2, t / 2, w - t, h - t, Math.Max(0, radius - t / 2));
            using var pen = new Pen(_accent, t);
            g.DrawPath(pen, path);
        }
        return _bmp;
    }

    float _pw, _need, _stickyW;
    (int, int, float) _stickyKey;

    /// <summary>登记一行内容（不含左右内边距）需要的宽度。</summary>
    void Need(float w) { if (w > _need) _need = w; }

    SizeF Layout(Snapshot d, AppSettings c) => c.Style switch
    {
        0 => Bar(d, c),
        1 => Panel(d, c),
        2 => Mini(d, c),
        _ => Detail(d, c),
    };

    // ---------- 基础绘制 ----------

    SolidBrush Brush(Color c)
    {
        int key = c.ToArgb();
        if (!_brushes.TryGetValue(key, out var b)) _brushes[key] = b = new SolidBrush(c);
        return b;
    }

    static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        float d = Math.Min(r * 2, Math.Min(w, h));
        var p = new GraphicsPath();
        if (d <= 0.5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    float W(string t, Font f) => _mg.MeasureString(t, f, PointF.Empty, _fmt).Width / _s;

    static float Ascent(Font f) =>
        f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);

    /// <summary>以基线定位绘制文字，返回逻辑宽度。</summary>
    float T(string t, Font f, Color c, float x, float baseline)
    {
        // 自定义强调色和底板接近时给 FPS 加描边，避免白底白字。
        if (_g != null && _outlineAccent && (f == _barFps || f == _fps15B || f == _big30B || f == _big36B))
        {
            float left = x * _s, top = baseline * _s - Ascent(f), d = Math.Max(1, _s);
            var border = Brush(TextC);
            _g.DrawString(t, f, border, left - d, top, _fmt);
            _g.DrawString(t, f, border, left + d, top, _fmt);
            _g.DrawString(t, f, border, left, top - d, _fmt);
            _g.DrawString(t, f, border, left, top + d, _fmt);
        }
        _g?.DrawString(t, f, Brush(c), x * _s, baseline * _s - Ascent(f), _fmt);
        return W(t, f);
    }

    float TR(string t, Font f, Color c, float right, float baseline)
    {
        float w = W(t, f);
        T(t, f, c, right - w, baseline);
        return w;
    }

    void Rect(Color c, float x, float y, float w, float h, float r = 0)
    {
        if (_g == null || w <= 0 || h <= 0) return;
        using var p = Rounded(x * _s, y * _s, w * _s, h * _s, r * _s);
        _g.FillPath(Brush(c), p);
    }

    void Graph(float x, float y, float w, float h, float[] hist)
    {
        if (_g == null) return;
        Rect(Color.FromArgb(22, Tint), x, y, w, h, 3);
        if (hist.Length < 2) return;
        float max = 0;
        foreach (var v in hist) max = Math.Max(max, v);
        max = Math.Max(max * 1.15f, 1f);
        var pts = new PointF[hist.Length];
        for (int i = 0; i < hist.Length; i++)
            pts[i] = new PointF((x + w * i / (hist.Length - 1)) * _s,
                (y + h - 2 - hist[i] / max * (h - 4)) * _s);
        using var pen = new Pen(_accent, 1.5f * _s) { LineJoin = LineJoin.Round };
        _g.DrawLines(pen, pts);
    }

    // ---------- 文本格式 ----------

    static string N0(float? v) => v.HasValue ? v.Value.ToString("0") : "--";
    static string N1(float? v) => v.HasValue ? v.Value.ToString("0.0") : "--";
    static string Pct(float? v) => N0(v) + "%";
    static string Temp(float? v) => N0(v) + "°C";
    static string Watt(float? v) => N0(v) + " W";
    static Color TempColor(float? v) => v >= 80 ? Hot : v >= 70 ? Warn : TextC;
    static string Ram(Snapshot d) => $"{N1(d.RamUsed)} / {N0(d.RamTotal)} GB";
    static string Vram(Snapshot d) => $"{N1(d.VramUsed)} / {N0(d.VramTotal)} GB";

    string ShortName(string name, float maxWidth)
    {
        foreach (var cut in new[] { "AMD ", "Intel(R) ", "Core(TM) ", "NVIDIA ", "GeForce ", "Intel " })
            name = name.Replace(cut, "");
        name = name.Trim();
        if (W(name, _lbl11) <= maxWidth) return name;
        while (name.Length > 1 && W(name + "…", _lbl11) > maxWidth) name = name[..^1];
        return name + "…";
    }

    // ---------- 横向排布（样式 A、C）----------

    void AddGroup(string? label)
    {
        if (_vals.Count == 0) return;
        if (_div && _any) _runs.Add(new Run("|", _barValue, Dim, 14));
        _div = false;
        bool lead = true;
        if (label != null)
        {
            _runs.Add(new Run(label, _lbl12, Muted, _any ? 14 : 0));
            lead = false;
        }
        foreach (var v in _vals)
        {
            _runs.Add(new Run(v.Text, v.Font, v.Color, lead ? (_any ? 14 : 0) : 6));
            lead = false;
        }
        _any = true;
        _vals.Clear();
    }

    // 英文、中文和数字的可见字高不同。只在字号变化后按实际栅格测量一次，
    // 实时数值按同一数字样本定位，避免读数变化时文字上下跳动。
    float BarBaseline(Run run, float height)
    {
        var font = run.Font;
        string sample = font == _lbl12 || font == _lbl11 || run.Text.StartsWith("--", StringComparison.Ordinal)
            ? run.Text : "0";
        if (_barBaselines.TryGetValue((font, sample), out float baseline)) return baseline;

        const int pad = 2;
        var size = Size.Ceiling(_mg.MeasureString(sample, font, PointF.Empty, _fmt));
        using var mask = new Bitmap(size.Width + 2 * pad, size.Height + 2 * pad);
        using (var g = Graphics.FromImage(mask))
        {
            g.TextRenderingHint = _mg.TextRenderingHint;
            g.DrawString(sample, font, Brushes.White, pad, pad, _fmt);
        }
        bool Blank(int y)
        {
            for (int x = 0; x < mask.Width; x++)
                if (mask.GetPixel(x, y).A >= 64) return false;
            return true;
        }
        int top = 0, bottom = mask.Height;
        while (top < bottom && Blank(top)) top++;
        while (bottom > top && Blank(bottom - 1)) bottom--;
        float origin = MathF.Floor((MathF.Ceiling(height * _s) - (bottom - top)) / 2f) - top + pad;
        return _barBaselines[(font, sample)] = (origin + Ascent(font)) / _s;
    }

    SizeF FlowRuns(float padX, float height, float? baseline = null)
    {
        float x = padX;
        foreach (var r in _runs)
        {
            x += r.Gap;
            if (r.Text == "|")
            {
                Rect(Dim, x, (height - 16) / 2, 1, 16);
                x += 1;
                continue;
            }
            float y = baseline ?? (_g == null ? 0 : BarBaseline(r, height));
            x += r.Font == _lbl11 || r.Font == _lbl12
                ? T(r.Text, r.Font, r.Color, x, y)
                : TTab(r.Text, r.Font, r.Color, x, y);
        }
        return new SizeF(x + padX, height);
    }

    // 样式 A：横条
    SizeF Bar(Snapshot d, AppSettings c)
    {
        _runs.Clear(); _vals.Clear(); _any = _div = false;

        if (c.Has(Metric.Fps))
        {
            _runs.Add(new Run(N0(d.Fps), _barFps, _accent, 0));
            _runs.Add(new Run("FPS", _lbl12, Muted, 6));
            _any = true;
        }
        if (c.Has(Metric.FrameTime)) _vals.Add((N1(d.FrameMs) + " ms", TextC, _barValue));
        AddGroup("帧时间");
        if (c.Has(Metric.Low1)) _vals.Add((N0(d.Low1), TextC, _barValue));
        AddGroup("1% Low");
        _div = true;

        if (c.Has(Metric.CpuLoad)) _vals.Add((Pct(d.CpuLoad), TextC, _barValue));
        if (c.Has(Metric.CpuTemp)) _vals.Add((Temp(d.CpuTemp), TempColor(d.CpuTemp), _barValue));
        if (c.Has(Metric.CpuPower)) _vals.Add((Watt(d.CpuPower), TextC, _barValue));
        AddGroup("CPU");
        _div = true;
        if (c.Has(Metric.GpuLoad)) _vals.Add((Pct(d.GpuLoad), TextC, _barValue));
        if (c.Has(Metric.GpuTemp)) _vals.Add((Temp(d.GpuTemp), TempColor(d.GpuTemp), _barValue));
        if (c.Has(Metric.GpuPower)) _vals.Add((Watt(d.GpuPower), TextC, _barValue));
        if (c.Has(Metric.Fan)) _vals.Add((N0(d.GpuFan) + " RPM", TextC, _barValue));
        AddGroup("GPU");
        _div = true;

        if (c.Has(Metric.Ram)) _vals.Add((N1(d.RamUsed) + " GB", TextC, _barValue));
        AddGroup("内存");
        if (c.Has(Metric.Vram)) _vals.Add((N1(d.VramUsed) + " GB", TextC, _barValue));
        AddGroup("显存");

        if (_runs.Count == 0) _runs.Add(new Run("未选择显示项", _lbl11, Muted, 0));
        return FlowRuns(17, 46);
    }

    // 样式 C：极简角标
    SizeF Mini(Snapshot d, AppSettings c)
    {
        _runs.Clear();
        bool fps = c.Has(Metric.Fps), temp = c.Has(Metric.GpuTemp);
        if (fps)
        {
            _runs.Add(new Run(N0(d.Fps), _fps15B, _accent, 0));
            _runs.Add(new Run("FPS", _lbl11, Muted, 8));
        }
        if (fps && temp) _runs.Add(new Run("·", _num12, Dim, 8));
        if (temp) _runs.Add(new Run(Temp(d.GpuTemp), _num12, TempColor(d.GpuTemp), fps ? 8 : 0));
        if (_runs.Count == 0) _runs.Add(new Run("FPS / GPU 温度未启用", _lbl11, Muted, 0));
        return FlowRuns(9, 24, 17);
    }

    // ---------- 样式 B：竖排面板 ----------

    SizeF Panel(Snapshot d, AppSettings c)
    {
        const float X = 12;
        float Wd = Math.Max(196, _pw), R = Wd - 12, Inner = Wd - 24;
        float y = 12;
        bool first = true;
        void Gap() { if (!first) y += 10; first = false; }

        void Row(string label, float? ratio)
        {
            if (_vals.Count == 0) return;
            Gap();
            float lw = T(label, _lbl12, Muted, X, y + 12);
            float right = R;
            for (int i = _vals.Count - 1; i >= 0; i--)
                right -= TR(_vals[i].Text, _num12, _vals[i].Color, right, y + 12) + 10;
            Need(lw + 14 + (R - right - 10));
            y += 16;
            if (ratio.HasValue)
            {
                y += 4;
                Rect(Color.FromArgb(34, Tint), X, y, Inner, 3, 1.5f);
                Rect(TextC, X, y, Inner * Math.Clamp(ratio.Value, 0, 1), 3, 1.5f);
                y += 3;
            }
            _vals.Clear();
        }

        _vals.Clear();
        if (c.Has(Metric.Fps))
        {
            Gap();
            float bw = T(N0(d.Fps), _big36B, _accent, X, y + 31);
            bw += 6 + T("FPS", _lbl11, Muted, X + bw + 6, y + 31);
            float side = 0;
            if (c.Has(Metric.Low1))
            {
                float vw = TR(N0(d.Low1), _num12, TextC, R, y + 13);
                side = vw + 5 + TR("1%", _lbl11, Muted, R - vw - 5, y + 13);
            }
            if (c.Has(Metric.FrameTime)) side = Math.Max(side, TR(N1(d.FrameMs) + " ms", _num12, TextC, R, y + 31));
            Need(bw + 16 + side);
            y += 36;
        }
        if (c.Has(Metric.FrameTime))
        {
            Gap();
            Graph(X, y, Inner, 32, d.History);
            y += 32;
        }

        if (c.Has(Metric.CpuLoad)) _vals.Add((Pct(d.CpuLoad), TextC, _num12));
        if (c.Has(Metric.CpuTemp)) _vals.Add((Temp(d.CpuTemp), TempColor(d.CpuTemp), _num12));
        if (c.Has(Metric.CpuPower)) _vals.Add((Watt(d.CpuPower), TextC, _num12));
        Row("CPU", c.Has(Metric.CpuLoad) ? (d.CpuLoad ?? 0) / 100f : null);

        if (c.Has(Metric.GpuLoad)) _vals.Add((Pct(d.GpuLoad), TextC, _num12));
        if (c.Has(Metric.GpuTemp)) _vals.Add((Temp(d.GpuTemp), TempColor(d.GpuTemp), _num12));
        if (c.Has(Metric.GpuPower)) _vals.Add((Watt(d.GpuPower), TextC, _num12));
        Row("GPU", c.Has(Metric.GpuLoad) ? (d.GpuLoad ?? 0) / 100f : null);

        if (c.Has(Metric.Fan)) { _vals.Add((N0(d.GpuFan) + " RPM", TextC, _num12)); Row("风扇", null); }
        if (c.Has(Metric.Ram)) { _vals.Add((Ram(d), TextC, _num12)); Row("内存", Ratio(d.RamUsed, d.RamTotal)); }
        if (c.Has(Metric.Vram)) { _vals.Add((Vram(d), TextC, _num12)); Row("显存", Ratio(d.VramUsed, d.VramTotal)); }

        if (first) { T("未选择显示项", _lbl11, Muted, X, y + 12); y += 16; }
        return new SizeF(Wd, y + 12);
    }

    static float Ratio(float? used, float? total) => used.HasValue && total > 0 ? used.Value / total.Value : 0;

    // ---------- 样式 D：详细面板 ----------

    /// <summary>一行内均匀铺开 1~3 组「标签 数值」：首项靠左，末项靠右，中间项居中。</summary>
    void Spread(List<(string Label, string Value, Color Color)> items, float x, float right, float baseline)
    {
        int n = items.Count;
        float total = 14 * (n - 1);
        for (int i = 0; i < n; i++)
        {
            var it = items[i];
            float lw = it.Label.Length > 0 ? W(it.Label, _lbl11) + 4 : 0;
            float w = lw + W(it.Value, _num12);
            total += w;
            float px = i == 0 ? x : i == n - 1 ? right - w : (x + right - w) / 2;
            if (lw > 0) T(it.Label, _lbl11, Muted, px, baseline);
            T(it.Value, _num12, it.Color, px + lw, baseline);
        }
        Need(total);
    }

    readonly List<(string Label, string Value, Color Color)> _items = new();

    SizeF Detail(Snapshot d, AppSettings c)
    {
        const float X = 12;
        float Wd = Math.Max(232, _pw), R = Wd - 12, Inner = Wd - 24;
        float y = 12;
        bool first = true;
        void Sec()
        {
            if (!first)
            {
                y += 10;
                Rect(Color.FromArgb(38, Tint), X, y, Inner, 1);
                y += 11;
            }
            first = false;
        }

        bool fps = c.Has(Metric.Fps), ft = c.Has(Metric.FrameTime), low = c.Has(Metric.Low1);
        if (fps || ft || low)
        {
            Sec();
            T("帧率", _lbl11, Muted, X, y + 12);
            if (ft) TR(N1(d.FrameMs) + " ms", _lbl11, Muted, R, y + 12);
            y += 16;
            if (fps)
            {
                y += 6;
                float bw = T(N0(d.Fps), _big30B, _accent, X, y + 26);
                T("FPS", _lbl11, Muted, X + bw + 6, y + 26);
                y += 30;
            }
            if (low)
            {
                y += 6;
                _items.Clear();
                _items.Add(("平均", N0(d.AvgFps), TextC));
                _items.Add(("1%", N0(d.Low1), TextC));
                _items.Add(("0.1%", N0(d.Low01), TextC));
                Spread(_items, X, R, y + 12);
                y += 16;
            }
            if (ft)
            {
                y += 6;
                Graph(X, y, Inner, 30, d.History);
                y += 30;
            }
        }

        if (c.HasAny(Metric.CpuLoad | Metric.CpuTemp | Metric.CpuPower))
        {
            Sec();
            float lw = T("CPU", _lbl11, Muted, X, y + 12);
            TR(ShortName(d.CpuName, Inner - lw - 12), _lbl11, Muted, R, y + 12);
            y += 22;
            _items.Clear();
            if (c.Has(Metric.CpuLoad)) _items.Add(("", Pct(d.CpuLoad), TextC));
            if (c.Has(Metric.CpuTemp)) _items.Add(("", Temp(d.CpuTemp), TempColor(d.CpuTemp)));
            if (c.Has(Metric.CpuPower)) _items.Add(("", Watt(d.CpuPower), TextC));
            Spread(_items, X, R, y + 12);
            y += 16;
            if (c.Has(Metric.CpuLoad) && d.Cores.Length > 0)
            {
                y += 6;
                int n = d.Cores.Length;
                float gap = n > 12 ? 2 : 3, bw = (Inner - gap * (n - 1)) / n;
                for (int i = 0; i < n; i++)
                {
                    float bh = Math.Max(1, Math.Clamp(d.Cores[i], 0, 100) / 100f * 18);
                    Rect(TextC, X + i * (bw + gap), y + 18 - bh, bw, bh, 1);
                }
                y += 18;
            }
        }

        if (c.HasAny(Metric.GpuLoad | Metric.GpuTemp | Metric.GpuPower | Metric.Fan | Metric.Vram))
        {
            Sec();
            float lw = T("GPU", _lbl11, Muted, X, y + 12);
            TR(ShortName(d.GpuName, Inner - lw - 12), _lbl11, Muted, R, y + 12);
            y += 16;
            _items.Clear();
            if (c.Has(Metric.GpuLoad)) _items.Add(("", Pct(d.GpuLoad), TextC));
            if (c.Has(Metric.GpuTemp)) _items.Add(("", Temp(d.GpuTemp), TempColor(d.GpuTemp)));
            if (c.Has(Metric.GpuPower)) _items.Add(("", Watt(d.GpuPower), TextC));
            if (_items.Count > 0)
            {
                y += 6;
                Spread(_items, X, R, y + 12);
                y += 16;
            }
            _items.Clear();
            if (c.Has(Metric.Fan)) _items.Add(("风扇", N0(d.GpuFan) + " RPM", TextC));
            if (c.Has(Metric.Vram)) _items.Add(("显存", N1(d.VramUsed) + " GB", TextC));
            if (_items.Count > 0)
            {
                y += 6;
                Spread(_items, X, R, y + 12);
                y += 16;
            }
        }

        if (c.Has(Metric.Ram))
        {
            Sec();
            Need(T("内存", _lbl11, Muted, X, y + 12) + 14 + TR(Ram(d), _num12, TextC, R, y + 12));
            y += 16;
        }

        if (first) { T("未选择显示项", _lbl11, Muted, X, y + 12); y += 16; }
        return new SizeF(Wd, y + 12);
    }

    public void Dispose()
    {
        DisposeFonts();
        foreach (var b in _brushes.Values) b.Dispose();
        _bmp?.Dispose();
        _mg.Dispose();
        _measureBmp.Dispose();
        _fmt.Dispose();
        _mono.Dispose(); _monoBold.Dispose(); _ui.Dispose();
    }
}
