namespace DeltaHarmonica.Audio;

/// <summary>播放参数。音色来自真实口琴采样，界面只保留总音量。</summary>
public sealed class AudioSettings
{
    /// <summary>0..1，总输出音量。默认 0.15（界面滑块 15），与滑块初值保持一致。</summary>
    public double Volume { get; set; } = 0.15;

    public AudioSettings Clone() => (AudioSettings)MemberwiseClone();
}
