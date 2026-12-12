using System.Drawing.Drawing2D;
using System.Reflection;

namespace DeltaHarmonica.UI;

/// <summary>
/// 程序标识。图标与界面用图都嵌在程序集里，单文件发布时也能取到，
/// 不依赖 exe 同目录是否存在资源文件。
/// </summary>
internal static class AppIcon
{
    private const string IcoResource = "DeltaHarmonica.Resources.app.ico";
    private const string PngResource = "DeltaHarmonica.Resources.app.png";

    private static Icon? _window;
    private static Image? _mark;

    /// <summary>窗口图标：标题栏、任务栏、Alt-Tab 都取这一枚。</summary>
    public static Icon? Window => _window ??= LoadIcon();

    /// <summary>界面里绘制的标识图，256 像素母版，按目标尺寸缩放。</summary>
    public static Image? Mark => _mark ??= LoadImage();

    /// <summary>在指定矩形内等比绘制标识。<paramref name="bounds"/> 为正方形时不会变形。</summary>
    public static void Draw(Graphics g, Rectangle bounds)
    {
        var mark = Mark;
        if (mark is null || bounds.Width <= 0 || bounds.Height <= 0) return;

        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(mark, bounds);
        g.Restore(state);
    }

    /// <summary>按 96 DPI 的设计尺寸换算成当前 DPI 的像素值，与窗体自动缩放保持一致。</summary>
    public static int Scale(Graphics g, int designPixels) =>
        (int)Math.Round(designPixels * g.DpiX / 96f);

    private static Stream? Open(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

    private static Icon? LoadIcon()
    {
        using var stream = Open(IcoResource);
        return stream is null ? null : new Icon(stream);
    }

    private static Image? LoadImage()
    {
        using var stream = Open(PngResource);
        if (stream is null) return null;
        using var loaded = Image.FromStream(stream);
        // 复制一份脱离流，避免流释放后图片失效
        return new Bitmap(loaded);
    }
}
