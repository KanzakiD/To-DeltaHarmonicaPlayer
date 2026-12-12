using System.Text.Json;

namespace DeltaHarmonica.UI;

/// <summary>
/// 背景设置。存在 <c>%APPDATA%\TO-Delta-Harmonica-Player\appearance.json</c>。
///
/// 用户选的图片会复制到同一目录，配置文件里存复制后的路径，原图移动或删除不会让背景失效。
/// 没有自定义图时回落到 exe 同目录的 background.jpg / png / bmp。
/// </summary>
public sealed class BackgroundSettings
{
    // 出厂默认取景，按成品内置图（4095×2299）调好。删掉 appearance.json、
    // 或点「恢复默认」「重置位置」都回到这组值，保证新装用户看到同一个画面。
    public const float FactoryZoom = 1.6105f;
    public const float FactoryOffsetX = 0.0036f;
    public const float FactoryOffsetY = 0.1229f;
    public const int FactoryBlur = 18;
    public const int FactoryDim = 58;

    public string? ImagePath { get; set; }
    public float Zoom { get; set; } = FactoryZoom;
    public float OffsetX { get; set; } = FactoryOffsetX;
    public float OffsetY { get; set; } = FactoryOffsetY;
    public int Blur { get; set; } = FactoryBlur;
    public int Dim { get; set; } = FactoryDim;

    public static string DirectoryPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TO-Delta-Harmonica-Player");

    public static string FilePath => System.IO.Path.Combine(DirectoryPath, "appearance.json");

    public static BackgroundSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new BackgroundSettings();
            var json = File.ReadAllText(FilePath, System.Text.Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<BackgroundSettings>(json) ?? new BackgroundSettings();
            settings.Normalize();
            return settings;
        }
        catch (IOException)
        {
            return new BackgroundSettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new BackgroundSettings();
        }
        catch (JsonException)
        {
            return new BackgroundSettings();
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
            // 写失败只影响下次启动是否记住外观，不影响当前使用
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public BackgroundSettings Clone() => new()
    {
        ImagePath = ImagePath,
        Zoom = Zoom,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        Blur = Blur,
        Dim = Dim,
    };

    public void Normalize()
    {
        Zoom = BackgroundLayout.ClampZoom(Zoom);
        OffsetX = BackgroundLayout.ClampOffset(OffsetX);
        OffsetY = BackgroundLayout.ClampOffset(OffsetY);
        Blur = Math.Clamp(Blur, 0, 40);
        Dim = Math.Clamp(Dim, 0, 85);
    }

    /// <summary>实际要加载的图片：自定义图优先，其次 exe 同目录的默认图。</summary>
    public string? ResolveImagePath()
    {
        if (!string.IsNullOrWhiteSpace(ImagePath) && File.Exists(ImagePath)) return ImagePath;
        return DefaultImagePath();
    }

    public static string? DefaultImagePath()
    {
        var dir = AppContext.BaseDirectory;
        foreach (var name in new[] { "background.jpg", "background.jpeg", "background.png", "background.bmp" })
        {
            var path = System.IO.Path.Combine(dir, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>把用户选的图片复制到配置目录，返回复制后的路径。</summary>
    public static string? CopyCustomImage(string source)
    {
        var ext = System.IO.Path.GetExtension(source).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp")) return null;

        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var dest = System.IO.Path.Combine(DirectoryPath, "background.custom" + ext);
            var same = string.Equals(System.IO.Path.GetFullPath(source), System.IO.Path.GetFullPath(dest),
                StringComparison.OrdinalIgnoreCase);
            if (same) return dest;   // 已经选的就是配置目录里的图，别删了再复制

            foreach (var old in Directory.GetFiles(DirectoryPath, "background.custom.*"))
            {
                File.Delete(old);
            }
            File.Copy(source, dest, overwrite: true);
            return dest;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
