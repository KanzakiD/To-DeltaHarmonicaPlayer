using System.Runtime.InteropServices;

namespace DeltaHarmonica.UI;

/// <summary>
/// 无系统标题栏窗口的两块基础件：客户区计算（<see cref="HandleNcCalcSize"/>）与命中测试常量。
/// 窗口仍保留 <c>WS_THICKFRAME</c>，贴边分屏、最大化动画、DWM 阴影、四边拖拽缩放继续由系统处理，
/// 只把系统标题栏那条非客户区裁掉，改由界面顶栏自己当标题栏。
/// </summary>
internal static class WindowChrome
{
    public const int WmNcCalcSize = 0x0083;
    public const int WmNcHitTest = 0x0084;

    public const int HtTransparent = -1;
    public const int HtClient = 1;
    public const int HtLeft = 10;
    public const int HtRight = 11;
    public const int HtTop = 12;
    public const int HtTopLeft = 13;
    public const int HtTopRight = 14;
    public const int HtBottom = 15;
    public const int HtBottomLeft = 16;
    public const int HtBottomRight = 17;
    public const int HtCaption = 2;

    private const int SmCxSizeFrame = 32;
    private const int SmCxPaddedBorder = 92;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NcCalcSizeParams
    {
        public Rect Rc0, Rc1, Rc2;
        public IntPtr Pos;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    /// <summary>四边用于缩放的宽度（系统边框 + 内边距），96 DPI 下为 8。</summary>
    public static int GripSize =>
        Math.Max(4, GetSystemMetrics(SmCxSizeFrame) + GetSystemMetrics(SmCxPaddedBorder));

    /// <summary>
    /// 把非客户区全部让给客户区，系统标题栏就不再绘制。
    /// 最大化时按边框厚度内缩，否则客户区会超出屏幕、底部被任务栏压住。
    /// </summary>
    public static bool HandleNcCalcSize(ref Message m, IntPtr handle)
    {
        if (m.Msg != WmNcCalcSize || m.WParam == IntPtr.Zero) return false;

        if (IsZoomed(handle))
        {
            // 最大化时窗口外框比工作区大一圈（每边 SM_CXSIZEFRAME + SM_CXPADDEDBORDER，96 DPI 下 8px），
            // 客户区要按这个量收回，否则内容贴屏幕边、底部被任务栏压住。纵向宽度与横向相同。
            var pad = GetSystemMetrics(SmCxSizeFrame) + GetSystemMetrics(SmCxPaddedBorder);
            var p = Marshal.PtrToStructure<NcCalcSizeParams>(m.LParam);
            p.Rc0.Left += pad;
            p.Rc0.Right -= pad;
            p.Rc0.Top += pad;
            p.Rc0.Bottom -= pad;
            Marshal.StructureToPtr(p, m.LParam, false);
        }

        m.Result = IntPtr.Zero;   // 0：客户区就是整窗，不再扣标题栏
        return true;
    }
}

/// <summary>
/// 顶栏面板。整块返回 <c>HTTRANSPARENT</c>，命中测试交给窗体，
/// 于是拖动、双击最大化、右键系统菜单都走系统那套，不用自己算鼠标位移。
/// 面板上的按钮是独立子窗口，点击不受影响。
/// </summary>
public class CaptionPanel : GlassPanel
{
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WindowChrome.WmNcHitTest)
        {
            m.Result = (IntPtr)WindowChrome.HtTransparent;
            return;
        }
        base.WndProc(ref m);
    }
}

/// <summary>顶栏上的文字：同样让出命中测试，避免光标压在标题上时拖不动窗口。</summary>
public class CaptionLabel : Label
{
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WindowChrome.WmNcHitTest)
        {
            m.Result = (IntPtr)WindowChrome.HtTransparent;
            return;
        }
        base.WndProc(ref m);
    }
}
