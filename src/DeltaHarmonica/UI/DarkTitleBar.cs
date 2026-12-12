using System.Runtime.InteropServices;

namespace DeltaHarmonica.UI;

/// <summary>
/// 把系统标题栏改成和主界面一致的深色。
///
/// Windows 10 1809+ 用沉浸式深色模式；Windows 11 再指定 caption / text / border 颜色。
/// 不改成无边框自绘，避免丢掉系统贴边、最大化和高 DPI 行为。
/// </summary>
internal static class DarkTitleBar
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int UseImmersiveDarkMode = 20;
    private const int UseImmersiveDarkModeOld = 19;
    private const int BorderColor = 34;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    public static void Apply(Form form)
    {
        if (!form.IsHandleCreated || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;

        var dark = 1;
        if (DwmSetWindowAttribute(form.Handle, UseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(form.Handle, UseImmersiveDarkModeOld, ref dark, sizeof(int));
        }

        var caption = ColorTranslator.ToWin32(Theme.Panel);
        var text = ColorTranslator.ToWin32(Theme.Text);
        var border = ColorTranslator.ToWin32(Theme.Border);
        DwmSetWindowAttribute(form.Handle, CaptionColor, ref caption, sizeof(int));
        DwmSetWindowAttribute(form.Handle, TextColor, ref text, sizeof(int));
        DwmSetWindowAttribute(form.Handle, BorderColor, ref border, sizeof(int));
    }
}
