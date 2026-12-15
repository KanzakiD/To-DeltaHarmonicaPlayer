using System.Reflection;
using DeltaHarmonica.Core;

namespace DeltaHarmonica.Audio;

/// <summary>
/// 内嵌口琴采样库（<c>Resources/harmonica_samples.bin</c>）。
///
/// 采样为 32 kHz 单声道 16 位 PCM，按真实口琴单音录制后处理：
/// 逐音校准到 12 平均律；每个音 = 原录音 0 秒起的自然起音段（约 4.4 秒，保留气息渐强）
/// + 约 1.35 秒的稳态循环体，循环点相位对齐并交叉淡化，长音在循环体里持续。
/// 存的是 C3–C#6（MIDI 48–85）38 个音，与游戏可用音域一致，每个音都直接播放
/// 对应音高的本音采样，不再做降调或升调。
/// </summary>
internal static class HarmonicaSamples
{
    public const int SampleRate = 32000;
    public const int FirstSampledPitch = 48;   // C3
    public const int LastSampledPitch = 85;    // C#6

    /// <summary>采样库归一化到 RMS 0.14；乘这个增益后单音响度与旧合成音色实测一致（约 0.068）。</summary>
    public const double VoiceGain = 0.68 / 0.14;

    private const string ResourceName = "DeltaHarmonica.Resources.harmonica_samples.bin";

    private static readonly object Gate = new();
    /// <summary>一个音的采样：Frames 为起音段 + 循环体，LoopStart 为循环体起始帧。</summary>
    public sealed class Note
    {
        public required float[] Frames { get; init; }
        public required int LoopStart { get; init; }
    }

    private static Dictionary<int, Note>? _notes;
    private static bool _tried;

    /// <summary>取某个音高的采样；可播放音域内每个音都有本音采样。</summary>
    public static bool TryGet(int pitch, out float[] frames, out int loopStart)
    {
        frames = Array.Empty<float>();
        loopStart = 0;
        if (!HarmonicaMap.IsPlayable(pitch)) return false;

        var notes = EnsureLoaded();
        if (notes is null || !notes.TryGetValue(pitch, out var note)) return false;

        frames = note.Frames;
        loopStart = note.LoopStart;
        return true;
    }

    /// <summary>已载入的采样音数（供自检确认资源完整）。</summary>
    public static int LoadedCount => EnsureLoaded()?.Count ?? 0;

    private static Dictionary<int, Note>? EnsureLoaded()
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

    private static Dictionary<int, Note>? Parse(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        var magic = reader.ReadBytes(4);
        if (magic.Length != 4 || magic[0] != 'T' || magic[1] != 'H' || magic[2] != 'S' || magic[3] != '2')
            return null;

        var rate = reader.ReadInt32();
        var count = reader.ReadInt32();
        if (rate != SampleRate || count <= 0 || count > 128) return null;

        var result = new Dictionary<int, Note>(count);
        for (var i = 0; i < count; i++)
        {
            var midi = reader.ReadInt32();
            var frames = reader.ReadInt32();
            var loopStart = reader.ReadInt32();
            if (frames <= 0 || frames > SampleRate * 12 || loopStart <= 0 || loopStart >= frames) return null;
            var data = new float[frames];
            for (var k = 0; k < frames; k++) data[k] = reader.ReadInt16() / 32768f;
            result[midi] = new Note { Frames = data, LoopStart = loopStart };
        }
        return result;
    }
}
