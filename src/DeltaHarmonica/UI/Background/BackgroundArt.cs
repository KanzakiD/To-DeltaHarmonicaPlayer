using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DeltaHarmonica.UI;

/// <summary>
/// 一张背景图 + 设置，渲染成窗口大小的缓存帧。
///
/// 主图按原始比例绘制；主图没有覆盖到的区域不是重复拉伸原图，而是用从图里取出的
/// 主色/副色画一层柔和的色块，再按“模糊”滑块做箱式模糊。这样竖图放进横窗口时，
/// 两侧不会出现被拉宽的人脸，也不会是生硬的纯黑边。
/// </summary>
public sealed class BackgroundArt : IDisposable
{
    private readonly Bitmap _source;
    private Bitmap? _frame;
    private Size _frameSize;
    private Bitmap? _colorField;
    private int _colorFieldBlur = -1;
    private bool _disposed;

    public System.Drawing.Image Source => _source;
    public BackgroundPalette Palette { get; }
    public BackgroundSettings Settings { get; }

    public BackgroundArt(System.Drawing.Image source, BackgroundSettings settings)
    {
        _source = Normalize(source);
        Settings = settings;
        Palette = BackgroundPalette.Extract(_source);
    }

    /// <summary>超大图先等比压到 4096 以内，避免用户选了一张 8K 图后每帧都从原图重采样。</summary>
    private static Bitmap Normalize(System.Drawing.Image source)
    {
        const int maxSide = 4096;
        if (source.Width <= maxSide && source.Height <= maxSide) return new Bitmap(source);

        var scale = Math.Min(maxSide / (float)source.Width, maxSide / (float)source.Height);
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(source, new Rectangle(0, 0, w, h));
        return bmp;
    }

    public static BackgroundArt? TryLoad(string? path, BackgroundSettings settings)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var image = System.Drawing.Image.FromFile(path);
            return new BackgroundArt(image, settings);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            // 不是可识别的图片格式
            return null;
        }
        catch (OutOfMemoryException)
        {
            // GDI+ 对损坏或伪装成图片的文件常抛这个
            return null;
        }
    }

    public void Invalidate()
    {
        _frame?.Dispose();
        _frame = null;
        _frameSize = Size.Empty;
        _colorField?.Dispose();
        _colorField = null;
        _colorFieldBlur = -1;
    }

    public Bitmap GetFrame(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) size = new Size(1, 1);
        if (_frame is not null && _frameSize == size) return _frame;

        _frame?.Dispose();
        _frame = Render(size);
        _frameSize = size;
        return _frame;
    }

    private Bitmap Render(Size size)
    {
        var w = Math.Max(1, size.Width);
        var h = Math.Max(1, size.Height);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        // 1) 主色模糊底色：主图没覆盖到的地方都看这一层
        var field = GetColorField();
        g.DrawImage(field, new Rectangle(0, 0, w, h));

        // 2) 主图：统一比例缩放，只改位置和大小，不改宽高比
        var rect = BackgroundLayout.ImageRect(_source.Size, new Size(w, h),
            Settings.Zoom, Settings.OffsetX, Settings.OffsetY);
        if (rect.Width > 0 && rect.Height > 0)
        {
            g.DrawImage(_source, rect);
        }

        // 3) 暗度：保证文字和谱面网格的对比度。用灰色而不是纯黑，整体呈黑灰而不是黑蓝
        var dim = Math.Clamp(Settings.Dim, 0, 85) * 255 / 100;
        if (dim > 0)
        {
            using var dimBrush = new SolidBrush(Color.FromArgb(dim, 20, 21, 23));
            g.FillRectangle(dimBrush, 0, 0, w, h);
        }
        using (var veil = new SolidBrush(Color.FromArgb(18, 38, 40, 44)))
        {
            g.FillRectangle(veil, 0, 0, w, h);
        }

        // 4) 上下渐暗，让顶部栏、底部控制条和中间内容自然过渡
        var band = Math.Max(1, h / 4);
        using (var top = new LinearGradientBrush(
                   new Rectangle(0, 0, w, band),
                   Color.FromArgb(100, 16, 17, 19),
                   Color.FromArgb(0, 0, 0, 0),
                   LinearGradientMode.Vertical))
        {
            g.FillRectangle(top, 0, 0, w, band);
        }
        using (var bottom = new LinearGradientBrush(
                   new Rectangle(0, h - band, w, band),
                   Color.FromArgb(0, 0, 0, 0),
                   Color.FromArgb(140, 16, 17, 19),
                   LinearGradientMode.Vertical))
        {
            g.FillRectangle(bottom, 0, h - band, w, band);
        }

        // 5) 降饱和：背景只做暗色纹理，保留明暗层次，颜色交给面板和功能色
        var muted = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g2 = Graphics.FromImage(muted))
        using (var attributes = new ImageAttributes())
        {
            attributes.SetColorMatrix(SaturationMatrix(0.55f));
            g2.DrawImage(bmp, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel, attributes);
        }
        bmp.Dispose();
        return muted;
    }

    private static ColorMatrix SaturationMatrix(float saturation)
    {
        var s = Math.Clamp(saturation, 0, 1);
        var inv = 1 - s;
        var r = 0.213f * inv;
        var g = 0.715f * inv;
        var b = 0.072f * inv;
        // ColorMatrix 的数组按列排列；转置后每个输出通道才拿到正确的 R/G/B 权重，
        // 否则降饱和会把整张图压成绿色。
        return new ColorMatrix(new[]
        {
            new[] { r + s, r, r, 0f, 0f },
            new[] { g, g + s, g, 0f, 0f },
            new[] { b, b, b + s, 0f, 0f },
            new[] { 0f, 0f, 0f, 1f, 0f },
            new[] { 0f, 0f, 0f, 0f, 1f },
        });
    }

    /// <summary>96×96 的主色色块，放大后就是柔和的背景；模糊滑块控制模糊遍数。</summary>
    private Bitmap GetColorField()
    {
        var blur = Math.Clamp(Settings.Blur, 0, 40);
        if (_colorField is not null && _colorFieldBlur == blur) return _colorField;

        _colorField?.Dispose();
        _colorFieldBlur = blur;

        const int n = 96;
        var bmp = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.Deep);

            DrawBlob(g, n * 0.28f, n * 0.30f, n * 0.62f, Palette.Dominant, 205);
            DrawBlob(g, n * 0.78f, n * 0.72f, n * 0.50f, Palette.Secondary, 135);
            DrawBlob(g, n * 0.50f, n * 0.48f, n * 0.95f, Palette.Glow, 55);
        }

        var passes = Math.Clamp(1 + blur / 6, 1, 7);
        _colorField = BoxBlur(bmp, passes, 3);
        bmp.Dispose();
        return _colorField;
    }

    private static void DrawBlob(Graphics g, float cx, float cy, float radius, Color color, int maxAlpha)
    {
        const int steps = 14;
        for (var i = 0; i < steps; i++)
        {
            var t = i / (float)steps;
            var r = radius * (1 - t);
            var alpha = (int)(maxAlpha * (1 - t) * (1 - t) / steps * 2.2);
            if (alpha <= 0 || r <= 0.5f) continue;
            using var brush = new SolidBrush(Color.FromArgb(Math.Min(255, alpha), color));
            g.FillEllipse(brush, cx - r, cy - r, r * 2, r * 2);
        }
    }

    private static Bitmap BoxBlur(Bitmap src, int passes, int radius)
    {
        var w = src.Width;
        var h = src.Height;
        var pixels = new int[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                pixels[y * w + x] = src.GetPixel(x, y).ToArgb();
            }
        }

        var a = new int[w * h];
        var b = new int[w * h];
        Array.Copy(pixels, a, pixels.Length);

        for (var p = 0; p < passes; p++)
        {
            BlurHorizontal(a, b, w, h, radius);
            BlurVertical(b, a, w, h, radius);
        }

        var dst = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                dst.SetPixel(x, y, Color.FromArgb(a[y * w + x]));
            }
        }
        return dst;
    }

    private static void BlurHorizontal(int[] src, int[] dst, int w, int h, int radius)
    {
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                var r = 0;
                var g = 0;
                var b = 0;
                var n = 0;
                var from = Math.Max(0, x - radius);
                var to = Math.Min(w - 1, x + radius);
                for (var i = from; i <= to; i++)
                {
                    var c = Color.FromArgb(src[row + i]);
                    r += c.R;
                    g += c.G;
                    b += c.B;
                    n++;
                }
                dst[row + x] = Color.FromArgb(r / n, g / n, b / n).ToArgb();
            }
        }
    }

    private static void BlurVertical(int[] src, int[] dst, int w, int h, int radius)
    {
        for (var x = 0; x < w; x++)
        {
            for (var y = 0; y < h; y++)
            {
                var r = 0;
                var g = 0;
                var b = 0;
                var n = 0;
                var from = Math.Max(0, y - radius);
                var to = Math.Min(h - 1, y + radius);
                for (var i = from; i <= to; i++)
                {
                    var c = Color.FromArgb(src[i * w + x]);
                    r += c.R;
                    g += c.G;
                    b += c.B;
                    n++;
                }
                dst[y * w + x] = Color.FromArgb(r / n, g / n, b / n).ToArgb();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _frame?.Dispose();
        _colorField?.Dispose();
        _source.Dispose();
    }
}
