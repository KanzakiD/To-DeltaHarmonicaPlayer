namespace DeltaHarmonica.Core;

public static class ScoreFactory
{
    /// <summary>
    /// 内置自检谱：从 C3 到 C#6 逐个半音走一遍，用来验证"键位 → 音高"映射与采样音域。
    /// 这里不是乐曲，是诊断工具。
    /// </summary>
    public static Score ScaleTest()
    {
        var score = new Score
        {
            Title = "音阶自检 · C3–C#6 全半音",
            Bpm = 100,
            GapMs = 30,
            Format = "builtin",
            SourceNote = "程序生成：48–85 每个半音一个音，用来核对键位与修饰键",
        };

        var beat = 0.0;
        for (var pitch = HarmonicaMap.MinPitch; pitch <= HarmonicaMap.MaxPitch; pitch++)
        {
            score.Notes.Add(new ScoreNote { StartBeat = beat, DurationBeat = 0.5, Pitch = pitch });
            beat += 0.5;
        }
        return score;
    }

    /// <summary>把简谱音高写成文字（导出/说明用）。</summary>
    public static string DescribePitches(IEnumerable<ScoreNote> notes)
    {
        var list = notes.Select(n => HarmonicaMap.JianpuName(n.Pitch)).ToList();
        return string.Join(" ", list);
    }
}
