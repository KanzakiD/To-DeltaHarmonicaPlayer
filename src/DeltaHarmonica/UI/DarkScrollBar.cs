using System.Drawing.Drawing2D;

namespace DeltaHarmonica.UI;

/// <summary>
/// 自绘竖向滚动条。
///
/// 原生 ListBox 的滚动条由系统主题绘制，深色界面里是一条浅灰白的竖条，与配色冲突；
/// 轨道颜色、滑块厚度、圆角都改不了，也无法跟随主题变量。按项目约定界面控件一律自绘，
/// 所以列表关闭原生滚动条（<see cref="ScrollBars.None"/>），由这个控件接管。
///
/// 只负责“滑块位置 ↔ 行号”的换算与拖动，不直接操作列表：位置变化时抛 <see cref="Scrolled"/>，
/// 由窗体把 <see cref="TopIndex"/> 写到列表上，避免两边各存一份状态。
/// </summary>
public sealed class DarkScrollBar : Control
{
    private const int MinThumbHeight = 26;
    private const int ThumbInset = 2;

    private static readonly Color TrackColor = Theme.Bg;
    private static readonly Color ThumbColor = Color.FromArgb(60, 63, 68);
    private static readonly Color ThumbHoverColor = Color.FromArgb(78, 82, 88);
    private static readonly Color ThumbDragColor = Color.FromArgb(98, 102, 110);

    private int _total;
    private int _visible = 1;
    private int _top;

    private bool _dragging;
    private bool _hover;
    private int _dragOffset;

    public DarkScrollBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw, true);
        Width = 10;
        TabStop = false;
        BackColor = TrackColor;
    }

    /// <summary>位置变化（拖动、点击轨道、滚轮）时触发，参数为新的首行行号。</summary>
    public event EventHandler? Scrolled;

    public int TopIndex => _top;

    /// <summary>行数、可见行数、当前首行。由窗体在列表变化后同步进来。</summary>
    public void SetRange(int total, int visible, int top)
    {
        _total = Math.Max(0, total);
        _visible = Math.Max(1, visible);
        _top = Math.Clamp(top, 0, MaxTop);
        Invalidate();
    }

    private int MaxTop => Math.Max(0, _total - _visible);

    private int TrackHeight => Math.Max(1, ClientSize.Height - ThumbInset * 2);

    /// <summary>滑块的位置与高度。抽成静态方法，自检可以直接验算边界。</summary>
    public static (int y, int h) ThumbGeometry(int trackHeight, int total, int visible, int top)
    {
        // 没有溢出就没有滑块：高度 0，调用方据此判断不画
        if (total <= 0 || total <= visible) return (ThumbInset, 0);

        var maxTop = total - visible;
        var h = (int)Math.Round(trackHeight * (double)visible / total);
        h = Math.Clamp(h, MinThumbHeight, Math.Max(MinThumbHeight, trackHeight));
        if (maxTop == 0) return (ThumbInset, h);

        var usable = Math.Max(0, trackHeight - h);
        var y = ThumbInset + (int)Math.Round(usable * (Math.Clamp(top, 0, maxTop) / (double)maxTop));
        return (y, h);
    }

    private Rectangle ThumbRect()
    {
        var (y, h) = ThumbGeometry(TrackHeight, _total, _visible, _top);
        return new Rectangle(ThumbInset, y, Math.Max(1, ClientSize.Width - ThumbInset * 2), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(TrackColor);

        if (_total <= _visible) return;   // 没有溢出就不画滑块，只留一条空轨道

        var rect = ThumbRect();
        var color = _dragging ? ThumbDragColor : _hover ? ThumbHoverColor : ThumbColor;
        using var brush = new SolidBrush(color);
        using var path = RoundedRect(rect, 4);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPath(brush, path);
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _total <= _visible) return;
        Focus();

        if (ThumbRect().Contains(e.Location))
        {
            _dragging = true;
            _dragOffset = e.Y - ThumbRect().Y;
            Capture = true;
            Invalidate();
            return;
        }

        // 点轨道空白处：按可见行数翻页
        var step = Math.Max(1, _visible);
        MoveTo(e.Y < ThumbRect().Y ? _top - step : _top + step);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragging)
        {
            var (_, h) = ThumbGeometry(TrackHeight, _total, _visible, _top);
            var usable = Math.Max(0, TrackHeight - h);
            if (usable > 0)
            {
                var rel = (e.Y - _dragOffset - ThumbInset) / (double)usable;
                MoveTo((int)Math.Round(Math.Clamp(rel, 0, 1) * MaxTop));
            }
            return;
        }

        var over = ThumbRect().Contains(e.Location);
        if (over == _hover) return;
        _hover = over;
        Cursor = over ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging) return;
        _hover = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_total <= _visible) return;
        MoveTo(_top - Math.Sign(e.Delta) * 3);
    }

    private void MoveTo(int top)
    {
        var next = Math.Clamp(top, 0, MaxTop);
        if (next == _top) return;
        _top = next;
        Invalidate();
        Scrolled?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// 不画原生竖向滚动条、自己处理滚轮的 ListBox。
///
/// WinForms 的 ListBox 没有 `Scrollbars` 属性，竖向滚动条由窗口样式 WS_VSCROLL 决定，
/// 溢出时系统一定画出来，而且用主题的浅色。这里在 <see cref="CreateParams"/> 里去掉该样式位。
///
/// **去掉 WS_VSCROLL 之后原生滚轮滚动也不再工作**：ListBox 判断能否滚动、滚到哪一行，
/// 依赖窗口滚动条的存在。所以滚轮必须在 <see cref="WndProc"/> 里自己接管，
/// 而且不能再把消息交给 base（否则原生处理与自绘处理各滚一次，速度翻倍）。
/// 键盘方向键仍走原生选中逻辑，滚动后由 `SelectedIndexChanged` 通知窗体同步滚动条。
/// </summary>
public sealed class NoScrollListBox : ListBox
{
    private const int WS_VSCROLL = 0x0020_0000;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_VSCROLL = 0x0115;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_ERASEBKGND = 0x0014;

    /// <summary>滚动位置变化（滚轮、键盘、代码设置）后触发，用于让自绘滚动条跟上。</summary>
    public event EventHandler? ScrollChanged;

    /// <summary>
    /// 滚动停下后延迟重画的计时器。系统滚动本身只是搬移像素，几乎不花时间；
    /// 每移动一行就整块重画（十几行背景 + 文字）才是拖动跟不上、曲名闪的根源。
    /// 所以滚动过程中先让系统搬，停手后再重画一次，把背景按窗口坐标归位。
    /// </summary>
    private readonly System.Windows.Forms.Timer _repaintDelay = new() { Interval = 90 };

    public NoScrollListBox()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        _repaintDelay.Tick += (_, _) =>
        {
            _repaintDelay.Stop();
            Invalidate();
        };
        Disposed += (_, _) => _repaintDelay.Dispose();
    }

    /// <summary>滚动过程中推迟整块重画；持续滚动则不断顺延，停手 90ms 后画一次。</summary>
    private void ScheduleRepaint()
    {
        _repaintDelay.Stop();
        _repaintDelay.Start();
    }

    private bool _blockErase = true;

    /// <summary>
    /// 列表项变化后放行一次背景擦除。平时滚动不擦背景：每行都会整块铺上背景帧和文字，
    /// 擦一遍只是多刷一次底色，反而让滚动发糊。但项数变少（搜索、切收藏）时，
    /// 下方空白区没有行去覆盖，必须让系统擦一次，否则会残留旧行。
    /// </summary>
    public void AllowEraseOnce()
    {
        _blockErase = false;
        Invalidate();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style &= ~WS_VSCROLL;
            return cp;
        }
    }

    /// <summary>一屏能显示的整行数，至少 1。</summary>
    public int VisibleRowCount => Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight));

    public int MaxTopIndex => Math.Max(0, Items.Count - VisibleRowCount);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_ERASEBKGND)
        {
            if (_blockErase)
            {
                m.Result = (IntPtr)1;   // 假装擦过了
                return;
            }
            _blockErase = true;
        }

        if (m.Msg == WM_MOUSEWHEEL)
        {
            // wParam 高 16 位是带符号的滚轮增量，正数向上滚
            var delta = (short)((long)m.WParam >> 16);
            var lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;   // 系统设成“整屏滚动”时 0 表示一屏，这里按 3 行处理
            ScrollByRows(-Math.Sign(delta) * lines);
            return;                       // 不再往下传，避免原生再滚一次
        }

        base.WndProc(ref m);

        // 键盘、点击选中也会让首行变化。系统滚动只搬移像素，行背景按窗口坐标绘制，
        // 不重画旧行就会跟错位置，所以停手后补一次整块重画。
        if (m.Msg is WM_VSCROLL or WM_KEYDOWN or WM_LBUTTONDOWN or WM_LBUTTONDBLCLK)
        {
            ScheduleRepaint();
        }
    }

    /// <summary>按行滚动，正数向下。越界夹住，位置没变就不触发事件。</summary>
    public void ScrollByRows(int rows)
    {
        if (Items.Count == 0 || rows == 0) return;
        var next = Math.Clamp(TopIndex + rows, 0, MaxTopIndex);
        if (next == TopIndex) return;
        TopIndex = next;
        ScheduleRepaint();   // 让系统先搬移，停手后再整块重画，行背景才会回到窗口坐标
        ScrollChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>供自绘滚动条设置位置，不重复触发同步。</summary>
    public void ScrollToRow(int row)
    {
        if (Items.Count == 0) return;
        var next = Math.Clamp(row, 0, MaxTopIndex);
        if (next == TopIndex) return;
        TopIndex = next;
        ScheduleRepaint();
    }
}
