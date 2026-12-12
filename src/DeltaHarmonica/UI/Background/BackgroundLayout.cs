using System.Drawing;

namespace DeltaHarmonica.UI;

/// <summary>
/// 背景图的几何计算。
///
/// 主图始终按原始宽高比缩放：<see cref="ImageRect"/> 用 max(宽比, 高比) 铺满窗口，
/// 不横向拉宽；超出窗口的部分由用户拖动/缩放决定显示哪一段。位置用视口宽高的比例表示，
/// 窗口大小变化时位置不会跳。
/// </summary>
public static class BackgroundLayout
{
    public const float MinZoom = 0.5f;
    public const float MaxZoom = 3.0f;
    public const float FitMargin = 1.0f;

    public static RectangleF ImageRect(Size image, Size viewport, float zoom, float offsetX, float offsetY)
    {
        if (image.Width <= 0 || image.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0)
        {
            return RectangleF.Empty;
        }

        var fit = Math.Max(viewport.Width / (float)image.Width, viewport.Height / (float)image.Height) * FitMargin;
        var scale = fit * Math.Clamp(zoom, MinZoom, MaxZoom);
        var w = image.Width * scale;
        var h = image.Height * scale;
        var cx = viewport.Width / 2f + offsetX * viewport.Width;
        var cy = viewport.Height / 2f + offsetY * viewport.Height;
        return new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
    }

    /// <summary>拖动时把偏移限制在一个仍能看到主图的范围内。</summary>
    public static float ClampOffset(float value) => Math.Clamp(value, -1.5f, 1.5f);

    public static float ClampZoom(float value) => Math.Clamp(value, MinZoom, MaxZoom);
}
