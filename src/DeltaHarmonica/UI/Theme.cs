using DeltaHarmonica.Core;

namespace DeltaHarmonica.UI;

internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(16, 17, 19);
    public static readonly Color Panel = Color.FromArgb(25, 26, 28);
    public static readonly Color PanelAlt = Color.FromArgb(32, 33, 36);
    public static readonly Color Border = Color.FromArgb(52, 54, 58);
    public static readonly Color Text = Color.FromArgb(232, 233, 235);
    public static readonly Color TextDim = Color.FromArgb(142, 145, 150);
    public static readonly Color Accent = Color.FromArgb(198, 242, 78);
    public static readonly Color AccentDark = Color.FromArgb(110, 138, 46);
    public static readonly Color Warn = Color.FromArgb(255, 176, 32);
    public static readonly Color Danger = Color.FromArgb(255, 92, 92);
    public static readonly Color Low = Color.FromArgb(88, 156, 214);
    public static readonly Color Mid = Color.FromArgb(198, 242, 78);
    public static readonly Color High = Color.FromArgb(240, 168, 92);

    private static string _family = "Microsoft YaHei UI";

    public static void InitFonts()
    {
        try
        {
            using var collection = new System.Drawing.Text.InstalledFontCollection();
            foreach (var family in collection.Families)
            {
                if (family.Name == "Microsoft YaHei UI")
                {
                    _family = family.Name;
                    return;
                }
            }
        }
        catch
        {
            // 取系统默认
        }
        _family = "Microsoft YaHei";
    }

    public static Font Font(float size, FontStyle style = FontStyle.Regular) => new(_family, size, style, GraphicsUnit.Point);

    public static Font Mono(float size, FontStyle style = FontStyle.Regular)
    {
        try { return new Font("Consolas", size, style, GraphicsUnit.Point); }
        catch { return Font(size, style); }
    }

    public static Color RegisterColor(int pitch)
    {
        var oct = (int)Math.Floor((pitch - HarmonicaMap.RootMidi) / 12.0);
        if (oct > 0) return High;
        if (oct < 0) return Low;
        return Mid;
    }
}
