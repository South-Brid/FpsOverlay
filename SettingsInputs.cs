using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace FpsOverlay;

/// <summary>滑条和精确百分比输入共用同一个值，拖动时立即更新预览。</summary>
sealed class PercentageSlider : Control
{
    readonly int _min, _max;
    readonly Action<int> _changed;
    readonly TextBox _number;
    int _value;
    float _scale = 1;
    Font? _numberFont;
    static readonly Color Field = Renderer.Hex("#1A2029"), Blue = Renderer.Hex("#77CFFF");

    public PercentageSlider(string label, int min, int max, Action<int> changed)
    {
        _min = min; _max = max; _changed = changed;
        AccessibleRole = AccessibleRole.Slider;
        AccessibleName = Text = label;
        DoubleBuffered = true; ResizeRedraw = true;
        TabStop = true;
        _number = new TextBox
        {
            BorderStyle = BorderStyle.None, BackColor = Field, ForeColor = Renderer.Hex("#EDF2FA"),
            TextAlign = HorizontalAlignment.Right, MaxLength = 3, AccessibleName = label + "百分比"
        };
        Controls.Add(_number);
        _number.Leave += (_, _) => Commit();
        _number.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            if (e.KeyCode == Keys.Escape) _number.Text = _value.ToString();
            e.SuppressKeyPress = true;
            Focus();
        };
        _number.Enter += (_, _) => _number.SelectAll();
        ArrangeNumber();
    }

    int P(float x) => (int)Math.Round(x * _scale);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float UiScale
    {
        get => _scale;
        set { if (_scale != value) { _scale = value; ArrangeNumber(); Invalidate(); } }
    }

    void ArrangeNumber()
    {
        if (_number == null) return;
        if (_numberFont == null || Math.Abs(_numberFont.Size - 14 * _scale) > .01f)
        {
            var old = _numberFont;
            _number.Font = _numberFont = new Font("Segoe UI", 14 * _scale, GraphicsUnit.Pixel);
            old?.Dispose();
        }
        _number.SetBounds(Width - P(60), (P(30) - _number.Height) / 2, P(32), _number.Height);
    }

    public void SetValue(int value)
    {
        _value = Math.Clamp(value, _min, _max);
        if (!_number.Focused || _value != value) _number.Text = _value.ToString();
        Invalidate();
    }

    void UpdateValue(int value)
    {
        value = Math.Clamp(value, _min, _max);
        if (value != _value) { SetValue(value); _changed(value); }
    }

    void Commit()
    {
        if (int.TryParse(_number.Text, out int value)) UpdateValue(value);
        _number.Text = _value.ToString();
    }

    void DragTo(int x) => UpdateValue(_min + (int)Math.Round((x - P(8)) * (double)(_max - _min) / Math.Max(1, Width - P(16))));

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); ArrangeNumber(); }
    protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.Y < P(31)) { _number.Focus(); _number.SelectAll(); Capture = false; return; }
        Focus(); Capture = true; DragTo(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = e.Y >= P(31) ? Cursors.Hand : Cursors.Default;
        if (Capture && e.Button == MouseButtons.Left) DragTo(e.X);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.Shift ? 1 : 5;
        int? next = e.KeyCode switch
        {
            Keys.Left or Keys.Down => _value - step, Keys.Right or Keys.Up => _value + step,
            Keys.PageUp => _value + 20, Keys.PageDown => _value - 20,
            Keys.Home => _min, Keys.End => _max, _ => null
        };
        if (next.HasValue) { e.Handled = true; UpdateValue(next.Value); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var field = new Rectangle(Width - P(67), 0, P(66), P(30) - 1);
        var radius = new Size(P(12), P(12));
        using var fill = new SolidBrush(Field);
        using var edge = new Pen(ContainsFocus ? Blue : Renderer.Hex("#303845"));
        g.FillRoundedRectangle(fill, field, radius);
        g.DrawRoundedRectangle(edge, field, radius);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        using var title = new Font("Microsoft YaHei UI", 15 * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var label = new Font("Segoe UI", 12 * _scale, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, Text, title, new Rectangle(0,0, Width - P(75), P(30)), ForeColor, flags);
        TextRenderer.DrawText(g, "%", _number.Font, new Rectangle(Width - P(25),0,P(22),P(30)), ForeColor, flags);
        int y = P(50), r = P(7);
        int pos = P(8) + (int)Math.Round((Width - P(16)) * (_value - _min) / (double)(_max - _min));
        using var track = new Pen(Renderer.Hex("#353E4A"), 4 * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(track, P(3), y, Width - P(3), y);
        track.Color = Blue;
        g.DrawLine(track, P(3), y, pos, y);
        using var knob = new SolidBrush(Renderer.Hex("#95D9FF"));
        using var ring = new Pen(Focused ? Color.White : Renderer.Hex("#20374A"), 3 * _scale);
        g.DrawEllipse(ring, pos-r-1, y-r-1, 2*r+2, 2*r+2);
        g.FillEllipse(knob, pos-r, y-r, 2*r, 2*r);
        var ends = new Rectangle(0, P(61), Width, P(18));
        var muted = Renderer.Hex("#99A8BC");
        TextRenderer.DrawText(g, _min+"%", label, ends, muted, flags);
        TextRenderer.DrawText(g, _max+"%", label, ends, muted, flags | TextFormatFlags.Right);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _numberFont?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>收起时与设置页同色，展开后沿用系统的列表键盘导航。</summary>
sealed class SettingsList : ComboBox
{
    float _scale = 1;
    Font? _font;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float UiScale
    {
        get => _scale;
        set
        {
            if (_scale == value && _font != null) return;
            _scale = value;
            var old = _font;
            Font = _font = new Font("Microsoft YaHei UI", 13 * value, GraphicsUnit.Pixel);
            ItemHeight = (int)Math.Round(30 * value);
            old?.Dispose();
        }
    }

    public SettingsList(string label)
    {
        AccessibleName = label;
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Renderer.Hex("#232C38");
        ForeColor = Renderer.Hex("#D3DFED");
        UiScale = 1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Renderer.Hex("#191E26"));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var corner = new SizeF(13 * _scale, 13 * _scale);
        using var bg = new SolidBrush(BackColor);
        using var border = new Pen(Renderer.Hex(Focused ? "#6DC6FF" : "#36404E"));
        g.FillRoundedRectangle(bg, bounds, corner);
        g.DrawRoundedRectangle(border, bounds, corner);
        using var arrow = new Pen(ForeColor, 1.6f * _scale) { LineJoin = LineJoin.Round };
        float x = Width - 17 * _scale, y = Height / 2f;
        g.DrawLines(arrow, new PointF[] { new(x - 4*_scale, y - 2*_scale), new(x, y + 2*_scale), new(x + 4*_scale, y - 2*_scale) });
        bounds.X = (int)(12 * _scale);
        bounds.Width -= (int)(44 * _scale);
        TextRenderer.DrawText(g, Text, Font, bounds, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool highlighted = (e.State & DrawItemState.Selected) != 0;
        using var brush = new SolidBrush(highlighted ? Renderer.Hex("#274662") : BackColor);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = e.Bounds;
        bounds.Inflate(-(int)(6 * _scale), 0);
        TextRenderer.DrawText(e.Graphics, Items[e.Index]?.ToString(), Font, bounds, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font?.Dispose();
        base.Dispose(disposing);
    }
}
