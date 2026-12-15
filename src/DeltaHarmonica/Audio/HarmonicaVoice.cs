namespace DeltaHarmonica.Audio;

/// <summary>
/// 一个口琴音：播放内嵌的真实口琴采样循环段，按音长做淡入与收音。
///
/// 采样本身已处理成同音高的稳定循环，所以这里只负责时间轴与包络：
///   · 起音 10ms 淡入，避免切进循环点时爆音；
///   · 持续段循环播放，短音与长音都是同一套口琴音色；
///   · 收音在按住时长的最后 35–110ms 内衰减，不超出游戏按键松开时刻；
///   · 低八度音用 B3 采样降调重采样（线性插值），音色仍来自同一套口琴采样。
/// </summary>
public sealed class HarmonicaVoice
{
    private readonly double _sampleRate;
    private readonly float[] _frames;
    private readonly double _step;          // 每个输出样本前进的采样帧数
    private readonly double _gain;
    private readonly double _holdSec;
    private readonly double _attackSec;
    private readonly double _releaseSec;

    private double _pos;

    public double StartSec { get; }
    public bool Finished { get; private set; }

    public HarmonicaVoice(double startSec, double holdSec, int pitch, double sampleRate)
    {
        StartSec = startSec;
        _sampleRate = sampleRate;
        _holdSec = Math.Max(0.04, holdSec);
        // 收音留在按住时长之内：试听与游戏共用时间轴，超出部分游戏里不会响。
        _releaseSec = Math.Clamp(_holdSec * 0.30, 0.035, 0.11);
        _attackSec = Math.Min(0.010, _holdSec * 0.4);

        if (HarmonicaSamples.TryGet(pitch, out var frames, out var rateRatio))
        {
            _frames = frames;
            _step = HarmonicaSamples.SampleRate / sampleRate * rateRatio;
            _gain = HarmonicaSamples.VoiceGain;
        }
        else
        {
            _frames = Array.Empty<float>();
            _step = 1;
            _gain = 0;
        }
    }

    /// <summary>渲染一段到目标缓冲。t0 为 buffer[offset] 对应的曲内时间（秒）。</summary>
    public void Render(float[] buffer, int offset, int count, double t0)
    {
        if (_frames.Length == 0)
        {
            Finished = true;
            return;
        }

        var dt = 1.0 / _sampleRate;
        var frames = _frames;
        var length = frames.Length;
        var relStart = _holdSec - _releaseSec;

        for (var i = 0; i < count; i++)
        {
            var local = t0 + i * dt - StartSec;
            if (local < 0) continue;
            if (local >= _holdSec)
            {
                Finished = true;
                break;
            }

            double env;
            if (local < _attackSec)
            {
                var x = local / _attackSec;
                env = x * x * (3 - 2 * x);
            }
            else if (local < relStart)
            {
                env = 1.0;
            }
            else
            {
                var r = (local - relStart) / Math.Max(1e-4, _releaseSec);
                env = Math.Pow(Math.Max(0, 1 - r), 1.4);
            }

            // 循环采样线性插值
            var pos = _pos;
            var i0 = (int)pos;
            if (i0 >= length) i0 = 0;
            var i1 = i0 + 1;
            if (i1 >= length) i1 = 0;
            var frac = pos - i0;
            var sample = frames[i0] + (frames[i1] - frames[i0]) * frac;

            buffer[offset + i] += (float)(sample * env * _gain);

            pos += _step;
            if (pos >= length) pos -= length;
            _pos = pos;
        }
    }
}
