using System.Reflection;
using DeltaHarmonica.Core;

namespace DeltaHarmonica.Audio;

/// <summary>
/// 内嵌口琴采样库（<c>Resources/harmonica_samples.bin</c>）。
///
/// 采样为 32 kHz 单声道 16 位 PCM，按真实口琴单音录制后处理成稳定循环段：
/// 逐音校准到 12 平均律、按音量归一化、循环点交叉淡化。
/// 存的是 B3–C#6（MIDI 59–85）27 个音；游戏里的低八度 C3–B3（MIDI 48–58）
/// 没有单独采样，播放时用 B3 采样降调重采样补齐。
/// </summary>
internal static class HarmonicaSamples
{
    public const int SampleRate = 32000;
    public const int FirstSampledPitch = 59;   // B3
    public const int LastSampledPitch = 85;    // C#6

    /// <summary>采样库归一化到 RMS 0.14；乘这个增益后单音响度与旧合成音色实测一致（约 0.068）。</summary>
    public const double VoiceGain = 0.68 / 0.14;

    private const string ResourceName = "DeltaHarmonica.Resources.harmonica_samples.bin";

    private static readonly object Gate = new();
    private static Dictionary<int, float[]>? _notes;
    private static bool _tried;

    /// <summary>取某个音高的循环采样；<paramref name="rateRatio"/> 为相对采样本音的播放速率（低八度小于 1）。</summary>
    public static bool TryGet(int pitch, out float[] frames, out double rateRatio)
    {
        frames = Array.Empty<float>();
        rateRatio = 1.0;
        if (!HarmonicaMap.IsPlayable(pitch)) return false;

        var notes = EnsureLoaded();
        if (notes is null) return false;

        if (notes.TryGetValue(pitch, out var own))
        {
            frames = own;
            return true;
        }

        if (pitch < FirstSampledPitch && notes.TryGetValue(FirstSampledPitch, out var baseFrames))
        {
            frames = baseFrames;
            rateRatio = Math.Pow(2.0, (pitch - FirstSampledPitch) / 12.0);
            return true;
        }
        return false;
    }

    /// <summary>已载入的采样音数（供自检确认资源完整）。</summary>
    public static int LoadedCount => EnsureLoaded()?.Count ?? 0;

    private static Dictionary<int, float[]>? EnsureLoaded()
    {
        if (_tried) return _notes;
        lock (Gate)
        {
            if (_tried) return _notes;
            _tried = true;
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
                if (stream is not null) _notes = Parse(stream);
            }
            catch (IOException)
            {
                _notes = null;
            }
            return _notes;
        }
    }

    private static Dictionary<int, float[]>? Parse(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        var magic = reader.ReadBytes(4);
        if (magic.Length != 4 || magic[0] != 'T' || magic[1] != 'H' || magic[2] != 'S' || magic[3] != '1')
            return null;

        var rate = reader.ReadInt32();
        var count = reader.ReadInt32();
        if (rate != SampleRate || count <= 0 || count > 128) return null;

        var result = new Dictionary<int, float[]>(count);
        for (var i = 0; i < count; i++)
        {
            var midi = reader.ReadInt32();
            var frames = reader.ReadInt32();
            if (frames <= 0 || frames > SampleRate * 10) return null;
            var data = new float[frames];
            for (var k = 0; k < frames; k++) data[k] = reader.ReadInt16() / 32768f;
            result[midi] = data;
        }
        return result;
    }
}
