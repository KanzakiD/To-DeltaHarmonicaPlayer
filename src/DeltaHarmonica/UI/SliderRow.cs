using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace DeltaHarmonica.UI;

/// <summary>
/// 一行自绘滑块：左侧名称、中间轨道、右侧数值。
///
/// 为什么不用系统 <see cref="TrackBar"/>：
/// 1) TrackBar 的高度由系统决定（约 45px，高 DPI 下更大），无法压到 30px，
///    行距小于该高度时相邻行会互相覆盖——表现为轨道被上一行截掉、滑块头位置错乱。
///    这类遮挡在 <c>--shot</c> 的 DrawToBitmap 里看不出来（它不模拟系统控件的真实绘制），
///    只有实际运行时才暴露。
/// 2) 项目其余控件全部用 GDI+ 自绘深色风格，原生 TrackBar 是浅色系统样式，风格不一致。
/// </summary>
public sealed class SliderRow : Control
{
    private const int TrackLeft = 52;
    private const int RightGutter = 40;   // 留给右侧数值
    private const int ThumbRadius = 6;

    private int _value;
    private bool _dragging;
    private bool _hover;

    public SliderRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        TabStop = true;
        Width = 312;
        Height = 30;
        BackColor = Theme.Panel;
    }

    public event EventHandler? ValueChanged;

    /// <summary>左侧名称。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Caption { get; set; } = string.Empty;

    /// <summary>最小值，默认 0。背景设置的缩放需要 50–300。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum { get; set; }

    /// <summary>最大值，默认 100。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get; set; } = 100;

    /// <summary>右侧数值后缀，例如 % 或 px。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Suffix { get; set; } = string.Empty;

    /// <summary>左侧名称与数值之间的实际取值范围。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum));
            if (v == _value)
            {
                Invalidate();
                return;
            }
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private int TrackRight => Math.Max(TrackLeft + 20, Width - RightGutter);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Backdrop.Paint(g, this, BackColor, 40);

        var cy = Height / 2;

        // 名称
        using (var font = Theme.Font(8.5f))
        using (var brush = new SolidBrush(Theme.TextDim))
        {
            var size = g.MeasureString(Caption, font);
            g.DrawString(Caption, font, brush, 0, (Height - size.Height) / 2);
        }

        // 轨道底
        var left = TrackLeft;
        var right = TrackRight;
        var width = right - left;
        using (var back = new SolidBrush(Theme.PanelAlt))
        {
            g.FillRectangle(back, new Rectangle(left, cy - 2, width, 4));
        }

        // 已填充段
        var span = Math.Max(1, Maximum - Minimum);
        var ratio = Math.Clamp((_value - Minimum) / (double)span, 0, 1);
        var thumbX = left + (int)Math.Round(ratio * width);
        var filled = thumbX - left;
        if (filled > 0)
        {
            using var fill = new SolidBrush(Theme.AccentDark);
            g.FillRectangle(fill, new Rectangle(left, cy - 2, filled, 4));
        }

        // 滑块头
        using (var thumb = new SolidBrush(_dragging || _hover ? Theme.Accent : Theme.Text))
        {
            g.FillEllipse(thumb, thumbX - ThumbRadius, cy - ThumbRadius, ThumbRadius * 2, ThumbRadius * 2);
        }
        if (Focused)
        {
            using var ring = new Pen(Theme.Accent, 1.4f);
            g.DrawEllipse(ring, thumbX - ThumbRadius - 2, cy - ThumbRadius - 2,
                ThumbRadius * 2 + 4, ThumbRadius * 2 + 4);
        }

        // 数值
        using (var font = Theme.Mono(8.5f))
        using (var brush = new SolidBrush(Theme.Text))
        {
            var text = _value + Suffix;
            var size = g.MeasureString(text, font);
            g.DrawString(text, font, brush, Width - size.Width, (Height - size.Height) / 2);
        }
    }

    private void SetFromMouse(int x)
    {
        var width = Math.Max(1, TrackRight - TrackLeft);
        var ratio = Math.Clamp((x - TrackLeft) / (double)width, 0, 1);
        Value = (int)Math.Round(Minimum + ratio * (Maximum - Minimum));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        Capture = true;
        Focus();
        SetFromMouse(e.X);
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_hover)
        {
            _hover = true;
            Invalidate();
        }
        if (_dragging) SetFromMouse(e.X);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        if (!_dragging) Invalidate();
        base.OnMouseLeave(e);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left:
            case Keys.Down:
                Value -= e.Shift ? 10 : 1;
                e.Handled = true;
                break;
            case Keys.Right:
            case Keys.Up:
                Value += e.Shift ? 10 : 1;
                e.Handled = true;
                break;
        }
        base.OnKeyDown(e);
    }
}
