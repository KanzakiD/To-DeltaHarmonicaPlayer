using System.Text.Json;

namespace DeltaHarmonica.UI;

/// <summary>
/// 全局热键设置。存在 <c>%APPDATA%\TO-Delta-Harmonica-Player\hotkeys.json</c>。
///
/// 只允许 F1–F24：全局热键是系统级的，绑到字母数字上会把聊天、编辑器里正常打字也吃掉。
/// 存储的是虚拟键码（F1=0x70 … F24=0x87），名字按 Windows 习惯还原成 F6 / F8。
/// </summary>
public sealed class HotkeySettings
{
    public const int FirstFunctionKey = 0x70;   // VK_F1
    public const int LastFunctionKey = 0x87;    // VK_F24
    public const int DefaultStartVk = 0x75;     // F6
    public const int DefaultStopVk = 0x77;      // F8

    public int StartVk { get; set; } = DefaultStartVk;
    public int StopVk { get; set; } = DefaultStopVk;

    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TO-Delta-Harmonica-Player");

    public static string FilePath => Path.Combine(DirectoryPath, "hotkeys.json");

    public static bool IsFunctionKey(int vk) => vk is >= FirstFunctionKey and <= LastFunctionKey;

    /// <summary>F1…F24；不合法的键码返回空串，界面上显示成"未设置"就不会骗人。</summary>
    public static string NameOf(int vk) => IsFunctionKey(vk) ? "F" + (vk - FirstFunctionKey + 1) : "";

    /// <summary>把两个键都收拾成可用状态：非法值回默认，两键相同时停止键顺延一个。</summary>
    public void Normalize()
    {
        if (!IsFunctionKey(StartVk)) StartVk = DefaultStartVk;
        if (!IsFunctionKey(StopVk)) StopVk = DefaultStopVk;
        if (StopVk == StartVk)
            StopVk = StartVk == LastFunctionKey ? FirstFunctionKey : StartVk + 1;
    }

    public static HotkeySettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new HotkeySettings();
            var json = File.ReadAllText(FilePath, System.Text.Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<HotkeySettings>(json) ?? new HotkeySettings();
            settings.Normalize();
            return settings;
        }
        catch (IOException)
        {
            return new HotkeySettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new HotkeySettings();
        }
        catch (JsonException)
        {
            return new HotkeySettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json, new System.Text.UTF8Encoding(false));
        }
        catch (IOException)
        {
            // 写失败只影响下次启动是否记住键位，不影响本次生效
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
