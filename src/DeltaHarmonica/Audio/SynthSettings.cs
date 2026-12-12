namespace DeltaHarmonica.Audio;

/// <summary>音色参数（全部是合成参数，没有任何录音采样）。</summary>
public sealed class SynthSettings
{
    /// <summary>0..1，簧片谐波的高频含量。越高越"亮"、越像簧片贴着嘴吹。</summary>
    public double Brightness { get; set; } = 0.55;

    /// <summary>0..1，气声（吹气噪声）比例。</summary>
    public double Breath { get; set; } = 0.45;

    /// <summary>0..1，颤音深度。真实口琴长音会有几个音分的自然颤音。</summary>
    public double Vibrato { get; set; } = 0.35;

    /// <summary>0..1，音量。默认 0.15（界面滑块 15），与滑块初值保持一致。</summary>
    public double Volume { get; set; } = 0.15;

    public SynthSettings Clone() => (SynthSettings)MemberwiseClone();
}
