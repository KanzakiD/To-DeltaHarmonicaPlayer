using DeltaHarmonica.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DeltaHarmonica.Audio;

/// <summary>
/// 试听播放器：按时间轴播放每个音（内嵌口琴采样），与游戏演奏共用同一份按下/松开时刻，
/// 所以试听听到的节奏、留白、长短就是游戏里会吹出来的效果。
/// </summary>
public sealed class PreviewPlayer : ISampleProvider
{
    public const int SampleRate = 48000;
    private const int Chunk = 480; // 10ms

    private readonly object _gate = new();
    private readonly List<PlayNote> _notes = new();
    private readonly List<HarmonicaVoice> _voices = new();
    private int _next;
    private long _samples;
    private double _totalSec;

    /// <summary>
    /// 主谱是否在播。false 时输出静音且时间冻结。
    /// 旧实现靠 WaveOut.Pause()，但 Stop 只把位置归零、声卡仍在拉数据，
    /// 于是"停止"实际变成了"从头再播一遍"——这是用户反馈"停不下来"的根因。
    /// </summary>
    private bool _running;

    // 单音试听（键位表点按）走独立通道：不与主谱时间轴互相干扰，
    // 也不会因为主谱暂停/停止而听不到声音。
    private readonly List<HarmonicaVoice> _solo = new();
    private long _soloSamples;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);

    public AudioSettings Settings { get; } = new();
    public bool Loop { get; set; }
    public bool IsFinished { get; private set; }
    public event Action? Finished;

    /// <summary>是否正在出声（暂停/停止后为 false）。</summary>
    public bool IsPlaying
    {
        get { lock (_gate) return _running; }
    }

    public double PositionSec
    {
        get { lock (_gate) return _samples / (double)SampleRate; }
    }

    public double TotalSec
    {
        get { lock (_gate) return _totalSec; }
    }

    public IReadOnlyList<PlayNote> Notes
    {
        get { lock (_gate) return _notes; }
    }

    public void Load(IReadOnlyList<PlayNote> notes, double startSec = 0)
    {
        lock (_gate)
        {
            _notes.Clear();
            _notes.AddRange(notes);
            _totalSec = notes.Count == 0
                ? 0
                : notes.Max(n => Math.Max(n.SlotEndMs, n.EndWithTailMs)) / 1000.0 + 0.12;
            SeekInternal(startSec);
            _running = false;
        }
    }

    public void Seek(double sec)
    {
        lock (_gate) SeekInternal(sec);
    }

    private void SeekInternal(double sec)
    {
        _voices.Clear();
        _samples = (long)Math.Max(0, Math.Round(sec * SampleRate));
        IsFinished = false;
        _next = 0;
        while (_next < _notes.Count && _notes[_next].StartMs / 1000.0 < sec) _next++;
    }

    /// <summary>开始或继续播放（从当前位置），用于试听按钮与暂停后恢复。</summary>
    public void Play()
    {
        lock (_gate)
        {
            if (_notes.Count == 0) return;
            _running = true;
            IsFinished = false;
        }
    }

    /// <summary>暂停：冻结时间与声音，保留位置，恢复后接着播（不回到开头）。</summary>
    public void PausePlayback()
    {
        lock (_gate) _running = false;
    }

    /// <summary>停止：回到开头并静音，同时截断所有正在响的音与单音试听。</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
            _voices.Clear();
            _solo.Clear();
            SeekInternal(0);
        }
    }

    private void SpawnUntil(double t)
    {
        while (_next < _notes.Count && _notes[_next].StartMs / 1000.0 <= t)
        {
            var note = _notes[_next];
            _voices.Add(new HarmonicaVoice(
                note.StartMs / 1000.0,
                note.HoldMs / 1000.0,
                note.Pitch,
                SampleRate));
            _next++;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            Array.Clear(buffer, offset, count);

            var remaining = count;
            var pos = offset;
            while (remaining > 0)
            {
                var chunk = Math.Min(remaining, Chunk);
                var tStart = _samples / (double)SampleRate;

                if (_running)
                {
                    SpawnUntil(tStart + chunk / (double)SampleRate);

                    for (var v = _voices.Count - 1; v >= 0; v--)
                    {
                        _voices[v].Render(buffer, pos, chunk, tStart);
                        if (_voices[v].Finished) _voices.RemoveAt(v);
                    }

                    _samples += chunk;

                    if (!IsFinished && _notes.Count > 0 &&
                        _samples / (double)SampleRate >= _totalSec && _voices.Count == 0)
                    {
                        if (Loop) RestartInternal();
                        else
                        {
                            IsFinished = true;
                            _running = false;
                            Task.Run(() => Finished?.Invoke());
                        }
                    }
                }

                // 单音试听独立推进，与主谱的播放/暂停状态无关
                if (_solo.Count > 0)
                {
                    var soloT0 = _soloSamples / (double)SampleRate;
                    for (var v = _solo.Count - 1; v >= 0; v--)
                    {
                        _solo[v].Render(buffer, pos, chunk, soloT0);
                        if (_solo[v].Finished) _solo.RemoveAt(v);
                    }
                }
                _soloSamples += chunk;

                pos += chunk;
                remaining -= chunk;
            }

            // 音量作用在主输出上：拖动滑块时，正在响的音也立刻跟随。
            var vol = (float)Math.Clamp(Settings.Volume, 0, 1);
            for (var i = offset; i < offset + count; i++)
            {
                var x = buffer[i] * vol;
                if (!float.IsFinite(x)) x = 0;
                buffer[i] = (float)Math.Tanh(x * 0.9) * 0.98f;
            }

            return count;
        }
    }

    /// <summary>单独试听一个音（用于键位表点按比对音高）。</summary>
    public void Audition(int pitch, double seconds = 0.6)
    {
        lock (_gate)
        {
            _solo.Add(new HarmonicaVoice(
                _soloSamples / (double)SampleRate, seconds, pitch, SampleRate));
        }
    }

    private void RestartInternal()
    {
        _voices.Clear();
        _samples = 0;
        _next = 0;
        IsFinished = false;
    }
}

/// <summary>把试听播放器接到系统声卡。</summary>
public sealed class AudioOutput : IDisposable
{
    private WaveOutEvent? _out;
    private SampleToWaveProvider16? _provider;

    public PreviewPlayer Player { get; }

    public bool Available { get; private set; }

    public AudioOutput()
    {
        Player = new PreviewPlayer();
        try
        {
            _provider = new SampleToWaveProvider16(Player);
            _out = new WaveOutEvent { DesiredLatency = 90, NumberOfBuffers = 3 };
            _out.Init(_provider);
            _out.Play();
            Available = true;
        }
        catch
        {
            // 没有可用音频设备时不影响演奏功能
            Available = false;
            _out = null;
            _provider = null;
        }
    }

    // 声卡保持一直播放（输出静音也算播放），播放/暂停/停止全部由 PreviewPlayer 内部
    // 的 _running 决定。这样不会出现"声卡被 Pause 后就再也不响"的状态错位。
    public void Dispose()
    {
        try
        {
            _out?.Stop();
            _out?.Dispose();
            _out = null;
            _provider = null;
        }
        catch
        {
            // 忽略关闭时的音频异常
        }
    }
}
