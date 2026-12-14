using System.Diagnostics;
using DeltaHarmonica.Core;

namespace DeltaHarmonica.Input;

public enum ActKind { KeyDown, KeyUp, MouseDown, MouseUp }

public sealed class KeyAct
{
    public double TimeMs;
    public ActKind Kind;
    public char Key;
    public int Mouse;
}

/// <summary>
/// 把时间轴翻译成"给游戏发什么、什么时候发"的动作序列，并高精度执行。
///
/// 这里是最容易出错、也是社区项目踩坑最多的地方：
///   · 游戏里"按住音符键不放、只切换鼠标修饰键"会重新起音 —— 所以换修饰键之前
///     必须先松开音符键，否则会多吹出一个中间音（比如 1 → #1 会先响一个 1）；
///   · 同一个音连续重复，必须"松开→再按下"，否则第二次不会重新起音；
///   · 修饰键按下必须在音符键之前，松开必须在音符键之后（顺序反了会串音）。
/// </summary>
public static class InputPlan
{
    private const double StepMs = 2.0;        // 修饰键动作之间的最小间隔
    private const double MinRetriggerMs = 14; // 同键重按的最小间隔

    public static List<KeyAct> Build(IReadOnlyList<PlayNote> notes, out List<string> warnings)
    {
        warnings = [];
        var acts = new List<KeyAct>(notes.Count * 4);

        var left = false;
        var middle = false;
        var right = false;
        double prevKeyUp = double.NegativeInfinity;
        char? prevKey = null;
        var late = 0;
        var maxLate = 0.0;

        foreach (var note in notes)
        {
            var wantLeft = note.Fingering.OctaveModifier < 0;
            var wantRight = note.Fingering.OctaveModifier > 0;
            var wantMiddle = note.Fingering.Sharp;
            var key = note.Fingering.Base.Key;

            var mods = new List<KeyAct>(4);
            if (left && !wantLeft) mods.Add(Mouse(ActKind.MouseUp, InputSender.MouseLeft));
            if (right && !wantRight) mods.Add(Mouse(ActKind.MouseUp, InputSender.MouseRight));
            if (middle && !wantMiddle) mods.Add(Mouse(ActKind.MouseUp, InputSender.MouseMiddle));
            if (!left && wantLeft) mods.Add(Mouse(ActKind.MouseDown, InputSender.MouseLeft));
            if (!right && wantRight) mods.Add(Mouse(ActKind.MouseDown, InputSender.MouseRight));
            if (!middle && wantMiddle) mods.Add(Mouse(ActKind.MouseDown, InputSender.MouseMiddle));

            left = wantLeft;
            right = wantRight;
            middle = wantMiddle;

            // 修饰键动作尽量安排在音符键之前；但绝不能早于上一个音的松键时刻
            var latestStart = note.StartMs - mods.Count * StepMs;
            var earliestStart = prevKeyUp > double.NegativeInfinity ? prevKeyUp + 0.5 : 0.0;
            var t = Math.Max(latestStart, earliestStart);
            if (t < 0) t = 0;

            foreach (var m in mods)
            {
                m.TimeMs = t;
                acts.Add(m);
                t += StepMs;
            }

            var down = Math.Max(note.StartMs, t);
            if (prevKey is not null && prevKey.Value == key)
            {
                down = Math.Max(down, prevKeyUp + MinRetriggerMs);
            }

            var diff = down - note.StartMs;
            if (diff > 4)
            {
                late++;
                maxLate = Math.Max(maxLate, diff);
            }

            acts.Add(new KeyAct { TimeMs = down, Kind = ActKind.KeyDown, Key = key });
            prevKey = key;

            var up = down + Math.Max(20, note.HoldMs);
            acts.Add(new KeyAct { TimeMs = up, Kind = ActKind.KeyUp, Key = key });
            prevKeyUp = up;
        }

        // 收尾：松开所有残留修饰键
        var tail = prevKeyUp > double.NegativeInfinity ? prevKeyUp + StepMs : 0;
        if (left) acts.Add(new KeyAct { TimeMs = tail, Kind = ActKind.MouseUp, Mouse = InputSender.MouseLeft });
        if (middle) acts.Add(new KeyAct { TimeMs = tail, Kind = ActKind.MouseUp, Mouse = InputSender.MouseMiddle });
        if (right) acts.Add(new KeyAct { TimeMs = tail, Kind = ActKind.MouseUp, Mouse = InputSender.MouseRight });

        acts.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

        if (late > 0)
        {
            warnings.Add($"{late} 个音因为修饰键切换被推迟，最大推迟 {maxLate:0}ms（建议把音间隔 gap 调到 25ms 以上）");
        }
        return acts;
    }

    private static KeyAct Mouse(ActKind kind, int button) => new() { Kind = kind, Mouse = button };
}

public sealed class GamePlayer : IDisposable
{
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _cancelled;

    public bool IsRunning { get; private set; }
    public bool DryRun { get; set; }
    public event Action<string>? Log;
    public event Action? Finished;

    public void Start(IReadOnlyList<PlayNote> notes, double countdownSec)
    {
        if (IsRunning) return;

        var acts = InputPlan.Build(notes, out var warnings);
        foreach (var w in warnings) Log?.Invoke("提示：" + w);

        IsRunning = true;
        _cancelled = false;
        _thread = new Thread(() => Run(acts, countdownSec))
        {
            IsBackground = true,
            Priority = ThreadPriority.Highest,
            Name = "harmonica-player",
        };
        _thread.Start();
    }

    private void Run(List<KeyAct> acts, double countdownSec)
    {
        InputSender.TimeBeginPeriod(1);
        try
        {
            if (countdownSec > 0)
            {
                Log?.Invoke($"倒计时 {countdownSec:0} 秒，请切回游戏并拿出口琴…");
                var until = Stopwatch.GetTimestamp() + (long)(countdownSec * Stopwatch.Frequency);
                while (Stopwatch.GetTimestamp() < until)
                {
                    if (_cancelled) return;
                    Thread.Sleep(20);
                }
            }

            if (DryRun)
            {
                Log?.Invoke($"【仅测试】共 {acts.Count} 个动作，不会发送到游戏");
                var last = acts.Count == 0 ? 0 : acts[^1].TimeMs;
                var target = Stopwatch.GetTimestamp() + (long)(last / 1000.0 * Stopwatch.Frequency);
                while (Stopwatch.GetTimestamp() < target)
                {
                    if (_cancelled) return;
                    Thread.Sleep(10);
                }
                Log?.Invoke("【仅测试】走完全部时间轴");
                return;
            }

            var sw = Stopwatch.StartNew();
            foreach (var act in acts)
            {
                if (_cancelled) return;
                WaitUntil(sw, act.TimeMs);
                if (_cancelled) return;

                switch (act.Kind)
                {
                    case ActKind.KeyDown:
                        InputSender.Key(act.Key, false);
                        break;
                    case ActKind.KeyUp:
                        InputSender.Key(act.Key, true);
                        break;
                    case ActKind.MouseDown:
                        InputSender.Mouse(act.Mouse, false);
                        break;
                    case ActKind.MouseUp:
                        InputSender.Mouse(act.Mouse, true);
                        break;
                }
            }
            Log?.Invoke("演奏结束");
        }
        catch (Exception ex)
        {
            Log?.Invoke("演奏异常：" + ex.Message);
        }
        finally
        {
            if (!DryRun)
            {
                try { InputSender.ReleaseAll(); } catch { /* 忽略 */ }
            }
            InputSender.TimeEndPeriod(1);
            IsRunning = false;
            Task.Run(() => Finished?.Invoke());
        }
    }

    private void WaitUntil(Stopwatch sw, double targetMs)
    {
        while (true)
        {
            if (_cancelled) return;
            var remaining = targetMs - sw.Elapsed.TotalMilliseconds;
            if (remaining <= 0) return;
            if (remaining > 3) Thread.Sleep(1);
            else if (remaining > 0.7) Thread.Sleep(0);
            else Thread.SpinWait(40);
        }
    }

    public void Stop()
    {
        var wasRunning = IsRunning;
        _cancelled = true;

        // 只有"这次真的在演奏"或"确实还按着键"才需要收尾松开。
        // 空闲状态下无条件 ReleaseAll() 会向系统注入抬起事件（桌面会冒右键菜单）。
        if (!wasRunning && !InputSender.HasHeld)
        {
            IsRunning = false;
            return;
        }

        try
        {
            if (!DryRun) InputSender.ReleaseAll();
        }
        catch
        {
            // 忽略
        }

        // 等演奏线程真的退出再返回：否则接着点「开始演奏」会撞上 IsRunning 还是 true，
        // 表现为"停了以后马上开始没反应"。线程每 1ms 检查一次取消标志，最多等 300ms。
        var thread = _thread;
        if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
        {
            try { thread.Join(300); } catch { /* 忽略 */ }
        }

        IsRunning = false;
        Log?.Invoke("已停止");
    }

    public void Dispose() => Stop();
}
