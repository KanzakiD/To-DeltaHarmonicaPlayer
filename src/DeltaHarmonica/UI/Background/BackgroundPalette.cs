using System.Drawing.Drawing2D;

namespace DeltaHarmonica.UI;

/// <summary>
/// 从背景图里取出的颜色。
///
/// 只取有饱和度的像素：截图、白底、灰噪点不参与。主色用来填主图没有覆盖到的区域，
/// 副色只做很轻的第二层光晕。功能色（警告、危险、音高红绿蓝）不跟着背景变，
/// 否则用户会分不清颜色本身代表什么。
/// </summary>
public sealed class BackgroundPalette
{
    public Color Dominant { get; }
    public Color Secondary { get; }
    public Color Deep { get; }
    public Color Glow { get; }
    public Color PanelTint { get; }
    public Color BorderTint { get; }
    public float Luminance { get; }

    private static readonly Color BasePanel = Color.FromArgb(25, 26, 28);
    private static readonly Color BaseBorder = Color.FromArgb(52, 54, 58);

    public static BackgroundPalette Default { get; } = new(
        Color.FromArgb(43, 128, 134),
        Color.FromArgb(104, 78, 136),
        0.55f);

    private BackgroundPalette(Color dominant, Color secondary, float luminance)
    {
        Dominant = dominant;
        Secondary = secondary;
        Luminance = luminance;
        Deep = Darken(dominant, 0.24);
        Glow = Lighten(dominant, 0.40);
        PanelTint = Blend(BasePanel, dominant, 0.08);
        BorderTint = Blend(BaseBorder, dominant, 0.18);
    }

    /// <summary>把图片缩到 64×64 后按色相分箱，取权重最大的两个色相。</summary>
    public static BackgroundPalette Extract(System.Drawing.Image image)
    {
        try
        {
            using var small = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, new Rectangle(0, 0, 64, 64));
            }

            const int bins = 36;   // 每 10°
            var weight = new double[bins];
            var sumR = new double[bins];
            var sumG = new double[bins];
            var sumB = new double[bins];
            var lumSum = 0.0;
            var lumCount = 0;

            for (var y = 0; y < 64; y++)
            {
                for (var x = 0; x < 64; x++)
                {
                    var c = small.GetPixel(x, y);
                    if (c.A < 200) continue;

                    var (h, s, l) = RgbToHsl(c);
                    lumSum += l;
                    lumCount++;

                    // 白底、灰阶、近黑都不参与主色判断
                    if (s < 0.12 || l > 0.90 || l < 0.04) continue;

                    var bin = (int)(h / 10.0) % bins;
                    var w = s * (1.0 - Math.Abs(l - 0.5) * 0.65);
                    weight[bin] += w;
                    sumR[bin] += c.R * w;
                    sumG[bin] += c.G * w;
                    sumB[bin] += c.B * w;
                }
            }

            var primary = -1;
            for (var i = 0; i < bins; i++)
            {
                if (weight[i] > 0 && (primary < 0 || weight[i] > weight[primary])) primary = i;
            }

            if (primary < 0)
            {
                return Default;
            }

            var dominant = Color.FromArgb(
                ClampByte(sumR[primary] / weight[primary]),
                ClampByte(sumG[primary] / weight[primary]),
                ClampByte(sumB[primary] / weight[primary]));

            // 副色：和主色相隔至少 40°，权重不低于主色的 8%
            var secondaryBin = -1;
            for (var i = 0; i < bins; i++)
            {
                if (i == primary || weight[i] <= 0) continue;
                var distance = CircularDistance(i, primary);
                if (distance < 4) continue;
                if (weight[i] < weight[primary] * 0.08) continue;
                if (secondaryBin < 0 || weight[i] > weight[secondaryBin]) secondaryBin = i;
            }

            var secondary = secondaryBin < 0
                ? FromHsl((HueOf(dominant) + 46) % 360, 0.42, 0.34)
                : Color.FromArgb(
                    ClampByte(sumR[secondaryBin] / weight[secondaryBin]),
                    ClampByte(sumG[secondaryBin] / weight[secondaryBin]),
                    ClampByte(sumB[secondaryBin] / weight[secondaryBin]));

            var luminance = lumCount == 0 ? 0.5f : (float)(lumSum / lumCount);
            return new BackgroundPalette(dominant, secondary, luminance);
        }
        catch
        {
            return Default;
        }
    }

    public static Color Blend(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            ClampByte(from.R + (to.R - from.R) * amount),
            ClampByte(from.G + (to.G - from.G) * amount),
            ClampByte(from.B + (to.B - from.B) * amount));
    }

    public static Color Darken(Color color, double amount)
    {
        return Blend(color, Color.Black, amount);
    }

    public static Color Lighten(Color color, double amount)
    {
        return Blend(color, Color.White, amount);
    }

    private static int CircularDistance(int a, int b)
    {
        var d = Math.Abs(a - b);
        return Math.Min(d, 36 - d);
    }

    private static (double h, double s, double l) RgbToHsl(Color c)
    {
        var r = c.R / 255.0;
        var g = c.G / 255.0;
        var b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-6) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        double h;
        if (Math.Abs(max - r) < 1e-6) h = (g - b) / d + (g < b ? 6 : 0);
        else if (Math.Abs(max - g) < 1e-6) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;

        return (h * 60.0, s, l);
    }

    private static double HueOf(Color c) => RgbToHsl(c).h;

    private static Color FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        var m = l - c / 2;
        (double r, double g, double b) rgb = h switch
        {
            < 60 => (c, x, 0),
            < 120 => (x, c, 0),
            < 180 => (0, c, x),
            < 240 => (0, x, c),
            < 300 => (x, 0, c),
            _ => (c, 0, x),
        };
        return Color.FromArgb(ClampByte((rgb.r + m) * 255), ClampByte((rgb.g + m) * 255), ClampByte((rgb.b + m) * 255));
    }

    private static int ClampByte(double v) => (int)Math.Clamp(Math.Round(v), 0, 255);
}
