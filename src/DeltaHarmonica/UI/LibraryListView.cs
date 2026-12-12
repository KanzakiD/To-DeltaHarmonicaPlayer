using System.Drawing;

namespace DeltaHarmonica.UI;

/// <summary>
/// 自绘曲库列表。
///
/// 为什么不用原生 ListBox：它滚动时只对客户区做像素搬移，不重画已有行。
/// 行背景是按窗口坐标绘制的，跟着内容一起上移就错位，看起来像"背景向上闪一下再回来"；
/// 要纠正就得整块重画，而原生控件每次重画又先擦一遍背景，于是又闪。
///
/// 这里整个客户区一次画完：背景帧铺满，再叠可见行。滚动只是改首行并重画，
/// 背景永远钉在窗口上，也没有擦除背景这一层。行内容（标题、副标题、星标）
/// 通过 <see cref="RowPainter"/> 交给窗体画，保持与曲库数据结构无关。
/// </summary>
public sealed class LibraryListView : Control
{
    public const int RowHeight = 42;

    /// <summary>右侧星标点击区宽度，与列表项绘制里的星标尺寸一致。</summary>
    public const int StarZoneWidth = 36;

    private static readonly SolidBrush HighlightBrush = new(Color.FromArgb(72, 44, 46, 50));
    private static readonly SolidBrush AccentBrush = new(Theme.Accent);

    private int _rowCount;
    private int _top;
    private int _selected = -1;

    public LibraryListView()
    {
        SetStyle(ControlStyles.UserPaint
                 | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw
                 | ControlStyles.StandardClick
                 | ControlStyles.StandardDoubleClick
                 | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Panel;
    }

    /// <summary>行内容绘制：Graphics、行矩形、行号、是否选中。背景和选中底色由控件自己画。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<Graphics, Rectangle, int, bool>? RowPainter { get; set; }

    public event EventHandler? SelectionChanged;
    public event EventHandler? ScrollChanged;

    /// <summary>点了某一行的星标区，参数为行号。</summary>
    public event Action<int>? StarClicked;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int RowCount
    {
        get => _rowCount;
        set
        {
            var next = Math.Max(0, value);
            if (next == _rowCount) return;
            _rowCount = next;
            Reload();
        }
    }

    public int ItemHeight => RowHeight;

    public int VisibleRowCount => Math.Max(1, ClientSize.Height / RowHeight);

    public int MaxTopIndex => Math.Max(0, _rowCount - VisibleRowCount);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int TopIndex
    {
        get => _top;
        set
        {
            var next = Math.Clamp(value, 0, MaxTopIndex);
            if (next == _top) return;
            _top = next;
            Invalidate();
            ScrollChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            var next = _rowCount == 0 ? -1 : Math.Min(value, _rowCount - 1);
            if (next < -1) next = -1;
            if (next == _selected) return;
            _selected = next;
            EnsureVisible(next);
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>项数变化后调用：钳制选中与首行，整体重画一次。</summary>
    public void Reload()
    {
        if (_selected >= _rowCount) _selected = _rowCount - 1;
        _top = Math.Clamp(_top, 0, MaxTopIndex);
        Invalidate();
        ScrollChanged?.Invoke(this, EventArgs.Empty);
    }

    public int IndexFromPoint(Point p)
    {
        if (p.Y < 0 || p.Y >= ClientSize.Height) return -1;
        var index = _top + p.Y / RowHeight;
        return index >= 0 && index < _rowCount ? index : -1;
    }

    public Rectangle GetItemRectangle(int index) =>
        new(0, (index - _top) * RowHeight, ClientSize.Width, RowHeight);

    public void ScrollByRows(int rows)
    {
        if (_rowCount == 0 || rows == 0) return;
        TopIndex = _top + rows;   // setter 会夹取、重画并通知滚动条
    }

    public void ScrollToRow(int row) => TopIndex = row;

    /// <summary>把某行滚进可见范围，行为与 ListBox 一致（只做最小移动）。</summary>
    private void EnsureVisible(int index)
    {
        if (index < 0) return;
        if (index < _top)
        {
            _top = index;
        }
        else if (index >= _top + VisibleRowCount)
        {
            _top = index - VisibleRowCount + 1;
        }
        else
        {
            return;
        }
        _top = Math.Clamp(_top, 0, MaxTopIndex);
        ScrollChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // 背景整块画一次，行只叠内容：滚动时背景不再跟着内容走
        Backdrop.Paint(g, this, Theme.Panel, 160);

        var painter = RowPainter;
        var last = Math.Min(_rowCount, _top + VisibleRowCount + 1);
        for (var i = _top; i < last; i++)
        {
            var rect = GetItemRectangle(i);
            var selected = i == _selected;
            if (selected)
            {
                g.FillRectangle(HighlightBrush, rect);
                g.FillRectangle(AccentBrush, rect.X, rect.Y + 4, 3, rect.Height - 8);
            }
            painter?.Invoke(g, rect, i, selected);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();

        var index = IndexFromPoint(e.Location);
        if (index < 0) return;

        // 右侧星标区只切收藏，不改变当前曲目
        if (e.X >= ClientSize.Width - StarZoneWidth - 6)
        {
            StarClicked?.Invoke(index);
            return;
        }

        SelectedIndex = index;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var lines = SystemInformation.MouseWheelScrollLines;
        if (lines <= 0) lines = 3;
        ScrollByRows(-Math.Sign(e.Delta) * lines);
    }

    protected override bool IsInputKey(Keys keyData) => keyData switch
    {
        Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End => true,
        _ => base.IsInputKey(keyData),
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var page = Math.Max(1, VisibleRowCount - 1);
        switch (e.KeyCode)
        {
            case Keys.Up:
                MoveSelection(-1);
                break;
            case Keys.Down:
                MoveSelection(1);
                break;
            case Keys.PageUp:
                MoveSelection(-page);
                break;
            case Keys.PageDown:
                MoveSelection(page);
                break;
            case Keys.Home:
                SelectedIndex = 0;
                break;
            case Keys.End:
                SelectedIndex = _rowCount - 1;
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    private void MoveSelection(int delta)
    {
        if (_rowCount == 0) return;
        SelectedIndex = _selected < 0 ? 0 : Math.Clamp(_selected + delta, 0, _rowCount - 1);
    }
}
