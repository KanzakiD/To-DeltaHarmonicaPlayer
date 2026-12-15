namespace DeltaHarmonica.Audio;

/// <summary>播放参数。音色来自真实口琴采样，界面只保留总音量。</summary>
public sealed class AudioSettings
{
    /// <summary>默认音量（界面滑块刻度 0–100）。界面初值与输出音量都以这里为准。</summary>
    public const int DefaultVolumePercent = 35;

    /// <summary>0..1，总输出音量。默认 0.35（界面滑块 35），与滑块初值保持一致。</summary>
    public double Volume { get; set; } = DefaultVolumePercent / 100.0;

    public AudioSettings Clone() => (AudioSettings)MemberwiseClone();
}
