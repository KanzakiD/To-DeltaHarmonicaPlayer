using System.Drawing;

namespace DeltaHarmonica.UI;

/// <summary>
/// 全局背景。只有一个主窗体，所以用静态入口；对话框预览使用自己的 <see cref="BackgroundArt"/>，
/// 不会改动这里。
///
/// 子控件绘制背景时，把整窗缓存帧按控件在窗体里的偏移裁一块画进去。这样即使控件嵌套、
/// 滚动，背景也能对齐，不依赖 WinForms 的透明背景链。
/// </summary>
public static class Backdrop
{
    private static BackgroundArt? _art;

    public static BackgroundArt? Art => _art;
    public static BackgroundPalette Palette => _art?.Palette ?? BackgroundPalette.Default;

    /// <summary>背景只服务主窗体；设置对话框里的控件不能误用主窗体的缓存帧。</summary>
    public static Form? Target { get; private set; }

    public static event EventHandler? Changed;

    public static void SetArt(BackgroundArt? art, Form? target = null)
    {
        Target = target ?? Target;
        if (ReferenceEquals(_art, art)) return;
        _art?.Dispose();
        _art = art;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void InvalidateArt()
    {
        _art?.Invalidate();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// 在控件内画背景帧，再叠一层指定颜色。
    /// 没有背景图时退化为纯色，保证所有开发期截图和旧布局仍然可读。
    /// </summary>
    public static void Paint(Graphics g, Control control, Color fallback, int overlayAlpha = 0, Rectangle? clip = null)
    {
        var state = g.Save();
        if (clip is not null) g.SetClip(clip.Value);

        var form = control.FindForm();
        if (_art is null || form is null || !ReferenceEquals(form, Target) ||
            !form.IsHandleCreated || !control.IsHandleCreated)
        {
            using var solid = new SolidBrush(fallback);
            g.FillRectangle(solid, clip ?? control.ClientRectangle);
            g.Restore(state);
            return;
        }

        var frame = _art.GetFrame(form.ClientSize);
        var origin = form.PointToClient(control.PointToScreen(Point.Empty));
        var dest = new Rectangle(-origin.X, -origin.Y, frame.Width, frame.Height);

        var target = clip ?? control.ClientRectangle;
        // 只画目标区域对应的那一块帧。列表每行都调这里，整帧 DrawImage 会让滚动明显卡顿
        var inter = Rectangle.Intersect(target, dest);
        if (inter.Width > 0 && inter.Height > 0)
        {
            var src = new Rectangle(inter.X - dest.X, inter.Y - dest.Y, inter.Width, inter.Height);
            g.DrawImage(frame, inter, src, GraphicsUnit.Pixel);
        }

        if (overlayAlpha > 0)
        {
            using var overlay = new SolidBrush(Color.FromArgb(Math.Clamp(overlayAlpha, 0, 255), fallback));
            g.FillRectangle(overlay, target);
        }
        g.Restore(state);
    }
}
