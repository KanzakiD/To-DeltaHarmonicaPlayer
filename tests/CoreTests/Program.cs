using System.Drawing;
using System.Text;
using NAudio.Wave;
using DeltaHarmonica.Audio;
using DeltaHarmonica.Core;
using DeltaHarmonica.UI;

namespace CoreTests;

internal static class Program
{
    private static int _failures;
    private static int _checks;

    private static void Check(bool condition, string name, string detail = "")
    {
        _checks++;
        if (condition) return;
        _failures++;
        Console.WriteLine($"  FAIL  {name} {detail}");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // 开发期工具：把任意曲谱文本渲成 wav，用来离线核对试听
        // 开发期工具：批量解析一个目录下所有曲谱，输出 CSV，用于核对曲库入库质量
        if (args.Length >= 3 && args[0] == "--verify-dir")
        {
            VerifyScores(args[1], args[2]);
            return 0;
        }

        // 开发期工具：把 m4a / mp3 / mp4 解码成 16bit wav，用于分析参考录音
        if (args.Length >= 3 && args[0] == "--decode")
        {
            DecodeToWav(args[1], args[2]);
            return 0;
        }

        if (args.Length >= 3 && args[0] == "--render")
        {
            RenderScoreToWav(args[1], args[2]);
            return 0;
        }

        Console.WriteLine("=== TO系列-三角洲口琴播放器 · 核心自检 ===");

        TestKeyMap();
        TestCoverage();
        TestFingering();
        var textScore = TestBundledScore();
        TestTimeline(textScore);
        TestMidi();
        TestSynth();
        TestTransport();
        TestIdleNoInjection();
        TestInputPlan();
        TestSliderRow();
        TestDarkScrollBar();
        TestBackground();
        TestLibrary();
        TestFavorites();
        TestRenderSong(textScore);

        Console.WriteLine();
        Console.WriteLine(_failures == 0
            ? $"全部通过：{_checks} 项检查"
            : $"{_failures} 项失败 / {_checks} 项检查");
        return _failures == 0 ? 0 : 1;
    }

    // ── 1. 键位 → 音高 ─────────────────────────────────────────
    private static void TestKeyMap()
    {
        Console.WriteLine("[1] 键位映射");
        Check(HarmonicaMap.RootMidi == 60, "中音 1 = C4 (MIDI 60)");

        var expected = new (char Key, int Pitch)[]
        {
            ('Z', 60), ('X', 62), ('C', 64), ('V', 65),
            ('B', 67), ('N', 69), ('M', 71), (',', 72),
        };
        foreach (var (key, pitch) in expected)
        {
            var fingering = HarmonicaMap.FingeringsFor(pitch)
                .FirstOrDefault(f => f.Base.Key == key && f.OctaveModifier == 0 && !f.Sharp);
            Check(fingering is not null, $"键 {key} → {HarmonicaMap.NoteName(pitch)}");
        }

        // 降八度：Z + 左键 = C3
        Check(HarmonicaMap.FingeringsFor(48).Any(f => f.Base.Key == 'Z' && f.OctaveModifier == -1 && !f.Sharp),
            "Z + 鼠标左键 = C3 (48)");
        // 升八度：逗号 + 右键 = C6
        Check(HarmonicaMap.FingeringsFor(84).Any(f => f.Base.Key == ',' && f.OctaveModifier == 1 && !f.Sharp),
            ", + 鼠标右键 = C6 (84)");
        // 升半音：逗号 + 右键 + 中键 = C#6
        Check(HarmonicaMap.FingeringsFor(85).Any(f => f.Base.Key == ',' && f.OctaveModifier == 1 && f.Sharp),
            ", + 右键 + 中键 = C#6 (85)");
        // 半音键只升不降：C4 不能再降
        Check(HarmonicaMap.FingeringsFor(47).Count == 0, "46/47 不可演奏");

        Check(HarmonicaMap.MinPitch == 48 && HarmonicaMap.MaxPitch == 85, "音域 48–85");
    }

    // ── 2. 全音域覆盖 ──────────────────────────────────────────
    private static void TestCoverage()
    {
        Console.WriteLine("[2] 全音域覆盖");
        var missing = new List<int>();
        var total = 0;
        for (var pitch = HarmonicaMap.MinPitch; pitch <= HarmonicaMap.MaxPitch; pitch++)
        {
            var list = HarmonicaMap.FingeringsFor(pitch);
            if (list.Count == 0) missing.Add(pitch);
            total += list.Count;
            foreach (var f in list)
            {
                Check(f.Pitch == pitch, $"按法自洽 {HarmonicaMap.NoteName(pitch)} / {f}");
            }
        }
        Check(missing.Count == 0, "48–85 每个半音都有按法", missing.Count > 0 ? string.Join(",", missing) : "");
        Console.WriteLine($"      可吹音 {HarmonicaMap.MaxPitch - HarmonicaMap.MinPitch + 1} 个半音 · 按法组合 {total} 种");
    }

    // ── 3. 指法优化 ───────────────────────────────────────────
    private static void TestFingering()
    {
        Console.WriteLine("[3] 指法优化");
        var notes = new List<ScoreNote>();
        for (var i = 0; i < 38; i++)
        {
            notes.Add(new ScoreNote { StartBeat = i, DurationBeat = 0.5, Pitch = 48 + i });
        }
        var result = FingeringOptimizer.Assign(notes);
        Check(result.Unplayable.Count == 0, "半音阶全部可分配指法");
        Check(result.Notes.Count == 38, "音符数量不变");
    }

    // ── 4. 内置曲谱解析 ───────────────────────────────────────
    private static Score TestBundledScore()
    {
        Console.WriteLine("[4] 曲谱解析（嘉豪小曲）");
        var path = FindScore("嘉豪小曲.txt");
        Check(path is not null, "找到内置曲谱");
        if (path is null) return ScoreFactory.ScaleTest();

        var parsed = ScoreParser.Parse(File.ReadAllText(path), "嘉豪小曲");
        var score = parsed.Score;

        Check(Math.Abs(score.Bpm - 121.19) < 0.01, "BPM=121.19（原谱速度）", score.Bpm.ToString());
        Check(score.GapMs == 30, "gap=30");
        Check(score.Notes.Count == 207, "音符 207 个", score.Notes.Count.ToString());
        Check(Math.Abs(score.TotalBeats - 124.5) < 1e-6, "总长 124.5 拍", score.TotalBeats.ToString("0.###"));

        // 时值必须来自原谱数据，不能只有均等的整拍
        var durations = score.Notes.Select(n => Math.Round(n.DurationBeat, 3)).Distinct().OrderBy(x => x).ToList();
        Check(durations.SequenceEqual(new double[] { 0.25, 0.5, 0.75, 1, 1.5 }), "时值分布含 1/4 1/2 3/4 1 1.5 拍",
            string.Join(" ", durations));

        var expected = new[] { 64, 64, 62, 64, 67, 65, 64, 64, 64 };
        for (var i = 0; i < expected.Length && i < score.Notes.Count; i++)
        {
            Check(score.Notes[i].Pitch == expected[i], $"第 {i + 1} 音 = {HarmonicaMap.NoteName(expected[i])}",
                HarmonicaMap.NoteName(score.Notes[i].Pitch));
        }

        // 首音是附点四分（1.5 拍）
        Check(Math.Abs(score.Notes[0].DurationBeat - 1.5) < 1e-6, "首音时值 1.5 拍",
            score.Notes[0].DurationBeat.ToString("0.###"));

        // 数字简谱等价性：同一段用数字写法解析，音高序列应完全一致
        var digitText = "@bpm=150\n3- 3 0 | 2 3 5 4 | 3- 3 3 | 2 5 6 2 | 3- 3 3 | 2 3 5 4 | 3 4 3 3";
        var digit = ScoreParser.Parse(digitText, "digit").Score;
        var keySeq = string.Join(",", score.Notes.Take(24).Select(n => n.Pitch));
        var digitSeq = string.Join(",", digit.Notes.Take(24).Select(n => n.Pitch));
        Check(keySeq == digitSeq, "按键谱与数字简谱解析结果一致", $"{keySeq} vs {digitSeq}");

        Console.WriteLine($"      BPM {score.Bpm:0} · {score.Notes.Count} 音 · {score.TotalBeats:0.###} 拍 · " +
                          $"{score.TotalMs / 1000.0:0.00}s");
        foreach (var w in parsed.Warnings) Console.WriteLine("      warn: " + w);
        return score;
    }

    // ── 5. 时间轴 ─────────────────────────────────────────────
    private static void TestTimeline(Score score)
    {
        Console.WriteLine("[5] 时间轴");
        var fingering = FingeringOptimizer.Assign(score.Notes);
        var timeline = Timeline.Build(score, fingering);

        Check(timeline.Notes.Count == score.Notes.Count, "时间轴音符数一致");
        var badHold = timeline.Notes.Count(n => n.HoldMs < Timeline.MinHoldMs - 1e-6);
        Check(badHold == 0, "没有短于 40ms 的按住", badHold.ToString());

        var overlap = 0;
        for (var i = 0; i < timeline.Notes.Count - 1; i++)
        {
            if (timeline.Notes[i].EndMs > timeline.Notes[i + 1].StartMs + 0.001) overlap++;
        }
        Check(overlap == 0, "没有重叠（口琴一次只能一个音）", overlap.ToString());

        // 按住 = 时值 - gap - 12ms
        var first = timeline.Notes[0];
        Check(Math.Abs(first.HoldMs - (first.DurationMs - 30 - 12)) < 1e-6, "首音按住 = 时值−gap−12ms",
            $"{first.HoldMs} vs {first.DurationMs}");

        var total = timeline.TotalMs / 1000.0;
        Console.WriteLine($"      {timeline.Notes.Count} 音 · {total:0.00}s · 修饰键切换 {fingering.ModifierChanges} 次");
        foreach (var w in timeline.Warnings) Console.WriteLine("      warn: " + w);
    }

    // ── 6. MIDI ───────────────────────────────────────────────
    private static void TestMidi()
    {
        Console.WriteLine("[6] MIDI 解析");
        var bytes = BuildTestMidi();
        var song = MidiSong.Parse(bytes);
        Check(song.Tracks.Count == 1, "1 条音轨", song.Tracks.Count.ToString());
        Check(song.Division == 480, "PPQ=480");
        Check(Math.Abs(song.InitialBpm - 120) < 0.6, "BPM=120", song.InitialBpm.ToString("0.##"));
        Check(song.Tracks[0].NoteCount == 4, "4 个音", song.Tracks[0].NoteCount.ToString());

        var importer = MidiImporter.Import(song, 0, 120, 30);
        Check(importer.Score.Notes.Count == 4, "导入 4 个音", importer.Score.Notes.Count.ToString());
        var pitches = string.Join(",", importer.Score.Notes.Select(n => n.Pitch));
        Check(pitches == "60,62,64,67", "音高 60,62,64,67", pitches);
        // 120bpm 四分音符 = 1 拍
        Check(Math.Abs(importer.Score.Notes[1].StartBeat - 1) < 0.01, "第二个音在第 1 拍",
            importer.Score.Notes[1].StartBeat.ToString("0.###"));
    }

    // ── 7. 合成器频率 ─────────────────────────────────────────
    private static void TestSynth()
    {
        Console.WriteLine("[7] 合成器");
        foreach (var (pitch, freq) in new[] { (69, 440.0), (60, 261.63), (84, 1046.5) })
        {
            var samples = RenderSingleNote(pitch, 0.6);
            var measured = GoertzelPeak(samples, freq * 0.9, freq * 1.1, 0.5);
            var ratio = measured / freq;
            Check(Math.Abs(ratio - 1) < 0.01, $"音高 {HarmonicaMap.NoteName(pitch)} ≈ {freq:0.0}Hz",
                $"实测 {measured:0.0}Hz");
        }

        // 音域两端 C3、F#3 与最高音 C#6 也必须在调上（每个音都是本音采样）
        foreach (var (pitch, freq) in new[] { (48, 130.81), (54, 185.0), (85, 1108.73) })
        {
            var samples = RenderSingleNote(pitch, 0.6);
            var measured = GoertzelPeak(samples, freq * 0.9, freq * 1.1, 0.5);
            var ratio = measured / freq;
            Check(Math.Abs(ratio - 1) < 0.01, $"边缘音高 {HarmonicaMap.NoteName(pitch)} ≈ {freq:0.00}Hz",
                $"实测 {measured:0.00}Hz");
        }

        // 八度核对：按住段波形在目标周期（1/f）上必须自相似。采样若低一个八度，
        // 目标周期只剩实际周期的一半，相关性为负，下面这项会失败（泛音法查不出八度错误）。
        foreach (var pitch in new[] { 48, 55, 60, 66, 72, 78, 85 })
        {
            var samples = RenderSingleNote(pitch, 0.5);
            var p = Periodicity(samples, PreviewPlayer.SampleRate, HarmonicaMap.Frequency(pitch));
            Check(p > 0.8, $"基频八度正确 {HarmonicaMap.NoteName(pitch)} 周期自相似", p.ToString("0.000"));
        }

        // 起音核对：采样从 0 秒原录音起播，开头是气息渐强（不是一上来就满音量）。
        // C4、C5 两段录音前 40ms 明显轻于 0.3 秒后；若回到"稳态循环 + 10ms 淡入"会接近 1。
        foreach (var pitch in new[] { 60, 72 })
        {
            var held = RenderSingleNote(pitch, 0.7);
            var sr = PreviewPlayer.SampleRate;
            var early = Rms(held.Skip((int)(0.005 * sr)).Take((int)(0.040 * sr)).ToArray());
            var later = Rms(held.Skip((int)(0.30 * sr)).Take((int)(0.15 * sr)).ToArray());
            Check(early < 0.45 * later && early > 0.0003,
                $"起音保留自然渐强 {HarmonicaMap.NoteName(pitch)}", $"前45ms {early:0.0000} / 0.3s后 {later:0.0000}");
        }

        var silent = RenderSingleNote(60, 0.4);
        var rms = Rms(silent);
        Check(rms > 0.02, "有实际输出（非静音）", rms.ToString("0.0000"));
        var peak = silent.Max(Math.Abs);
        Check(peak <= 1.0, "不削顶", peak.ToString("0.000"));

        // 长音：起音段约 4.4 秒，之后进入循环体；8 秒后仍在响，不能播完起音就断声
        var longNote = RenderSingleNote(72, 8.0);
        var tail = longNote.Skip(longNote.Length - PreviewPlayer.SampleRate / 2).ToArray();
        var tailRms = Rms(tail);
        Check(tailRms > 0.02, "8 秒长音尾部持续有声（循环不断）", tailRms.ToString("0.0000"));
    }

    private static double[] RenderSingleNote(int pitch, double seconds)
    {
        var player = new PreviewPlayer();
        var note = new PlayNote
        {
            StartMs = 0,
            DurationMs = seconds * 1000,
            HoldMs = seconds * 1000,
            Pitch = pitch,
            Fingering = HarmonicaMap.FingeringsFor(pitch)[0],
        };
        player.Load([note], 0);
        player.Play();
        var total = (int)((seconds + 0.2) * PreviewPlayer.SampleRate);
        var buffer = new float[total];
        player.Read(buffer, 0, total);
        return buffer.Select(x => (double)x).ToArray();
    }

    /// <summary>目标周期上的归一化自相关峰值：基频正确时接近 1，低八度时接近 -1。</summary>
    private static double Periodicity(double[] x, int sr, double freq)
    {
        var skip = (int)(0.08 * sr);
        var len = Math.Min(x.Length - skip, (int)(0.26 * sr));
        var best = -1.0;
        var lagMin = (int)(sr / freq * 0.97);
        var lagMax = (int)(sr / freq * 1.03) + 1;
        for (var lag = lagMin; lag <= lagMax; lag++)
        {
            if (len - lag < sr / 100) continue;
            double xy = 0, xx = 0, yy = 0;
            for (var i = 0; i < len - lag; i++)
            {
                var a = x[skip + i];
                var b = x[skip + i + lag];
                xy += a * b;
                xx += a * a;
                yy += b * b;
            }
            var c = xy / Math.Sqrt(Math.Max(1e-18, xx * yy));
            if (c > best) best = c;
        }
        return best;
    }

    private static double GoertzelPeak(double[] samples, double from, double to, double seconds)
    {
        var best = from;
        var bestPower = -1.0;
        for (var f = from; f <= to; f += 0.5)
        {
            var power = Goertzel(samples, f, seconds);
            if (power > bestPower) { bestPower = power; best = f; }
        }
        return best;
    }

    private static double Goertzel(double[] samples, double freq, double seconds)
    {
        var n = Math.Min(samples.Length, (int)(seconds * PreviewPlayer.SampleRate));
        var start = samples.Length - n;
        var w = 2 * Math.PI * freq / PreviewPlayer.SampleRate;
        var coeff = 2 * Math.Cos(w);
        double s0 = 0, s1 = 0, s2 = 0;
        for (var i = 0; i < n; i++)
        {
            s0 = samples[start + i] + coeff * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return s1 * s1 + s2 * s2 - coeff * s1 * s2;
    }

    private static double Rms(double[] samples)
    {
        var sum = 0.0;
        foreach (var s in samples) sum += s * s;
        return Math.Sqrt(sum / samples.Length);
    }

    // ── 7.3 试听走带控制 ───────────────────────────────────────
    // 回归防护：旧实现里 Stop() 只把播放位置归零，声卡仍在拉数据，
    // 于是"停止"实际等于"从头再播一遍"（用户反馈"点了停止停不下来"）。
    private static void TestTransport()
    {
        Console.WriteLine("[7.3] 试听走带控制（播放 / 暂停 / 停止）");

        var score = ScoreFactory.ScaleTest();
        var timeline = Timeline.Build(score, FingeringOptimizer.Assign(score.Notes));
        var player = new PreviewPlayer();
        player.Load(timeline.Notes, 0);

        var block = new float[4800];  // 0.1s
        player.Read(block, 0, block.Length);
        Check(block.All(x => x == 0), "载入后未点播放时静音");
        Check(player.PositionSec == 0, "载入后位置在 0");
        Check(!player.IsPlaying, "载入后 IsPlaying=false");

        player.Play();
        var b2 = new float[4800];
        player.Read(b2, 0, b2.Length);
        Check(b2.Any(x => Math.Abs(x) > 1e-3), "点击播放后有声");
        var posAfterPlay = player.PositionSec;
        Check(posAfterPlay > 0.05, "播放时位置在前进", posAfterPlay.ToString("0.###"));

        player.PausePlayback();
        var b3 = new float[4800];
        player.Read(b3, 0, b3.Length);
        Check(b3.All(x => Math.Abs(x) < 1e-6), "暂停后立即静音");
        Check(Math.Abs(player.PositionSec - posAfterPlay) < 1e-6, "暂停时位置冻结（不会偷偷往前跑）");
        Check(!player.IsPlaying, "暂停后 IsPlaying=false");

        player.Play();
        var b4 = new float[4800];
        player.Read(b4, 0, b4.Length);
        Check(player.PositionSec > posAfterPlay, "继续后从暂停点接着播，不回到开头");

        player.Stop();
        var b5 = new float[4800];
        player.Read(b5, 0, b5.Length);
        Check(b5.All(x => Math.Abs(x) < 1e-6), "停止后完全静音（关键回归：旧版会从头再响一遍）");
        Check(player.PositionSec == 0, "停止后位置回到 0");
        Check(!player.IsPlaying, "停止后 IsPlaying=false");

        // 停止后再点播放，应该从头开始
        player.Play();
        var b6 = new float[4800];
        player.Read(b6, 0, b6.Length);
        Check(player.PositionSec > 0 && player.PositionSec < 0.5, "停止后再播放从头开始",
            player.PositionSec.ToString("0.###"));

        // 单音试听不受主谱状态影响：停止状态下也要能响
        player.Stop();
        player.Audition(72, 0.5);
        var b7 = new float[4800];
        player.Read(b7, 0, b7.Length);
        Check(b7.Any(x => Math.Abs(x) > 1e-3), "停止状态下点键位表仍能听到单音");
        Check(player.PositionSec == 0, "单音试听不推进主谱位置");
    }

    // ── 7.9 自绘滚动条几何 ─────────────────────────────────────
    // 回归防护：原生 ListBox 滚动条由系统主题绘制，深色界面里是一条浅灰白竖条。
    // 改成自绘后，滑块位置算错就会出现"滑块到底了但列表没到底"的错觉，这里守住换算边界。
    private static void TestDarkScrollBar()
    {
        Console.WriteLine("[7.9] 自绘滚动条几何");
        const int track = 336;

        var (y0, h0) = DeltaHarmonica.UI.DarkScrollBar.ThumbGeometry(track, 535, 13, 0);
        Check(y0 == 2, "首行时滑块贴轨道顶端（偏移等于内缩量）", y0.ToString());
        Check(h0 >= 26, "滑块有最小高度，条目再多也不会细成一根线", h0.ToString());

        var (yTop, _) = DeltaHarmonica.UI.DarkScrollBar.ThumbGeometry(track, 535, 13, 522);
        Check(Math.Abs(yTop + h0 - (track + 2)) <= 1, "末行时滑块底边贴轨道底端",
            $"{yTop}+{h0} vs {track + 2}");

        var mid = DeltaHarmonica.UI.DarkScrollBar.ThumbGeometry(track, 535, 13, 261);
        Check(mid.y > y0 && mid.y < yTop, "中间位置落在首末之间", mid.y.ToString());

        var (_, hAll) = DeltaHarmonica.UI.DarkScrollBar.ThumbGeometry(track, 8, 13, 0);
        Check(hAll == 0, "条目少于可见行时滑块高度为 0（不画滑块）", hAll.ToString());

        // 可见行数占满时不应出现"1 行也要滚"的假溢出
        var (_, hOne) = DeltaHarmonica.UI.DarkScrollBar.ThumbGeometry(track, 1, 13, 0);
        Check(hOne == 0, "只有 1 条目时不画滑块", hOne.ToString());
    }

    // ── 7.10 背景布局、取色与预览交互 ───────────────────────────
    // 回归防护：竖版背景图铺进横窗口时，最容易出现"为了填满而横向拉宽"。
    // 这里守住三件事：主图比例不变、缩放只改大小不改比例、拖动只改位置；
    // 取色必须能从白底图里分出主色与副色。
    private static void TestBackground()
    {
        Console.WriteLine("[7.10] 背景布局、取色与预览交互");

        var image = new Size(4095, 2299);   // 与成品内置图一致，顺带覆盖横版背景
        var viewport = new Size(1260, 800);
        var rect = DeltaHarmonica.UI.BackgroundLayout.ImageRect(image, viewport, 1f, 0, 0);

        var sourceRatio = image.Width / (float)image.Height;
        var drawRatio = rect.Width / rect.Height;
        Check(Math.Abs(sourceRatio - drawRatio) < 0.002f, "主图保持原始宽高比", $"{drawRatio:0.###}");
        Check(rect.Width >= viewport.Width - 1 && rect.Height >= viewport.Height - 1,
            "默认铺满整个窗口，不是只占中间", $"{rect.Width:0.#}×{rect.Height:0.#}");
        Check(Math.Abs(rect.Left + rect.Width / 2 - viewport.Width / 2f) < 1, "主图水平居中",
            (rect.Left + rect.Width / 2).ToString("0.#"));

        var zoomed = DeltaHarmonica.UI.BackgroundLayout.ImageRect(image, viewport, 2f, 0, 0);
        Check(Math.Abs(zoomed.Width - rect.Width * 2) < 2, "缩放 2× 只放大宽高，不改比例",
            zoomed.Width.ToString("0.#"));
        Check(Math.Abs(zoomed.Width / zoomed.Height - sourceRatio) < 0.002f, "放大后比例仍不变");

        // 出厂取景：新装用户或点「恢复默认」后看到的画面，必须铺满且不拉伸
        var factory = DeltaHarmonica.UI.BackgroundLayout.ImageRect(image, viewport,
            DeltaHarmonica.UI.BackgroundSettings.FactoryZoom,
            DeltaHarmonica.UI.BackgroundSettings.FactoryOffsetX,
            DeltaHarmonica.UI.BackgroundSettings.FactoryOffsetY);
        Check(factory.Width >= viewport.Width - 1 && factory.Height >= viewport.Height - 1,
            "出厂取景铺满窗口", $"{factory.Width:0.#}×{factory.Height:0.#}");
        Check(Math.Abs(factory.Width / factory.Height - sourceRatio) < 0.002f, "出厂取景不改变比例");

        var moved = DeltaHarmonica.UI.BackgroundLayout.ImageRect(image, viewport, 1f, 0.1f, 0);
        Check(Math.Abs((moved.Left + moved.Width / 2) - (rect.Left + rect.Width / 2) - 126) < 1,
            "偏移 0.1 等于视口宽度的 10%", (moved.Left - rect.Left).ToString("0.#"));

        var settings = new DeltaHarmonica.UI.BackgroundSettings
        {
            Zoom = 9f,
            OffsetX = 8f,
            OffsetY = -8f,
            Blur = 99,
            Dim = -5,
        };
        settings.Normalize();
        Check(settings.Zoom <= DeltaHarmonica.UI.BackgroundLayout.MaxZoom, "缩放上限被夹住", settings.Zoom.ToString());
        Check(Math.Abs(settings.OffsetX) <= 1.5f && Math.Abs(settings.OffsetY) <= 1.5f, "拖动偏移被夹住");
        Check(settings.Blur <= 40 && settings.Dim >= 0, "模糊/暗度被夹到合法范围");

        // 白底图：左侧 3/4 青绿，右侧 1/4 紫色，主色应偏青绿，副色应偏紫
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            using var teal = new SolidBrush(Color.FromArgb(24, 138, 150));
            using var purple = new SolidBrush(Color.FromArgb(122, 72, 158));
            g.FillRectangle(teal, 0, 0, 48, 64);
            g.FillRectangle(purple, 48, 0, 16, 64);
        }

        var palette = DeltaHarmonica.UI.BackgroundPalette.Extract(bmp);
        Check(palette.Dominant.G > palette.Dominant.R && palette.Dominant.B > palette.Dominant.R,
            "主色识别为青绿色", palette.Dominant.ToString());
        Check(palette.Secondary.B > palette.Secondary.R, "副色识别为紫色", palette.Secondary.ToString());

        using var art = new DeltaHarmonica.UI.BackgroundArt(bmp, new DeltaHarmonica.UI.BackgroundSettings());
        using var preview = new DeltaHarmonica.UI.BackgroundPreview
        {
            Width = 600,
            Height = 400,
            Art = art,
        };

        preview.ZoomAt(new Point(300, 200), 1.2f);
        Check(art.Settings.Zoom > 1.0f, "滚轮缩放更新 zoom", art.Settings.Zoom.ToString("0.###"));

        var beforeX = art.Settings.OffsetX;
        preview.DragBy(60, 0);
        Check(art.Settings.OffsetX > beforeX, "拖动改变水平位置", art.Settings.OffsetX.ToString("0.###"));

        var beforeY = art.Settings.OffsetY;
        preview.DragBy(0, -40);
        Check(art.Settings.OffsetY < beforeY, "拖动改变垂直位置", art.Settings.OffsetY.ToString("0.###"));

        var frame = art.GetFrame(new Size(640, 480));
        Check(frame.Width == 640 && frame.Height == 480, "背景帧尺寸与视口一致");
        Check(frame.GetPixel(4, 4).A > 200, "未覆盖区域不是透明空洞");
    }

    // ── 7.6 音量滑块控件 ───────────────────────────────────────
    // 回归防护：旧实现用系统 TrackBar，高度约 45px 且不可压缩，行距 30px 时
    // 相邻行互相覆盖——真实运行时只剩音量一行完整，其余三行轨道被上一行截断。
    // 改用自绘控件后行高固定 30px，与行距一致。这里守住数值映射与事件约定。
    private static void TestSliderRow()
    {
        Console.WriteLine("[7.6] 音量滑块控件（自绘）");

        using var row = new DeltaHarmonica.UI.SliderRow { Caption = "音量" };
        var events = 0;
        row.ValueChanged += (_, _) => events++;

        Check(row.Value == 0, "初始值为 0");
        Check(row.Height == 30, "行高 30px（与行距相等，不会覆盖相邻行）", row.Height.ToString());

        row.Value = 25;
        Check(row.Value == 25, "设置 25 → 25");
        Check(events == 1, "值变化触发一次事件", events.ToString());

        row.Value = 25;
        Check(events == 1, "重复设置同值不触发事件（避免无谓重算音色）", events.ToString());

        row.Value = -10;
        Check(row.Value == 0, "低于下限夹到 0");
        row.Value = 500;
        Check(row.Value == 100, "高于上限夹到 100");
        Check(events == 3, "两次越界各触发一次事件", events.ToString());

        // 默认音量只有一处定义：AudioSettings.DefaultVolumePercent，界面滑块初值引用它
        var defaults = new DeltaHarmonica.Audio.AudioSettings();
        Check(DeltaHarmonica.Audio.AudioSettings.DefaultVolumePercent == 35 && Math.Abs(defaults.Volume - 0.35) < 1e-9,
            "音量默认 35", $"滑块 {DeltaHarmonica.Audio.AudioSettings.DefaultVolumePercent} / 输出 {defaults.Volume:0.00}");
    }

    // ── 7.4 空闲时绝不能碰系统键鼠 ─────────────────────────────
    // 回归防护：程序启动/切歌时会走 ApplyScore → StopGame → GamePlayer.Stop()。
    // 如果 Stop() 在空闲状态还无条件 ReleaseAll()，就会往桌面注入鼠标右键抬起，
    // 用户能看见鼠标位置冒出一个右键菜单。这一条就是守住这件事。
    private static void TestIdleNoInjection()
    {
        Console.WriteLine("[7.4] 空闲状态不注入键鼠");

        var before = DeltaHarmonica.Input.InputSender.SentCount;

        // 从未启动过的 Player 上调用 Stop()：不应发出任何抬起事件
        var player = new DeltaHarmonica.Input.GamePlayer();
        player.Stop();
        player.Stop();
        player.Dispose();

        // 空闲状态下直接 ReleaseAll()：因为没有任何键/键位被按下过，应为空操作
        DeltaHarmonica.Input.InputSender.ReleaseAll();

        Check(DeltaHarmonica.Input.InputSender.SentCount == before,
            "空闲时 Stop()/ReleaseAll() 不向系统注入任何事件",
            $"多发了 {DeltaHarmonica.Input.InputSender.SentCount - before} 次");
        Check(!DeltaHarmonica.Input.InputSender.HasHeld, "空闲时没有键被认为按着");
    }

    // ── 7.5 游戏输入计划 ──────────────────────────────────────
    private static void TestInputPlan()
    {
        Console.WriteLine("[7.5] 输入计划");
        var score = ScoreFactory.ScaleTest();          // 全音域 → 覆盖所有修饰键组合
        var fingering = FingeringOptimizer.Assign(score.Notes);
        var timeline = Timeline.Build(score, fingering);
        var acts = DeltaHarmonica.Input.InputPlan.Build(timeline.Notes, out var warnings);

        Check(acts.Count >= timeline.Notes.Count * 2, "每个音至少一对按下/松开", acts.Count.ToString());
        Check(acts.All(a => a.TimeMs >= -1e-6), "没有负时间（不会抢占开始前的时间）");

        // 按时间顺序重放，维护"哪些键按着、哪些鼠标键按着"
        var keysDown = new HashSet<char>();
        var mouse = new bool[3];
        var keyDownEvents = new List<(double Time, char Key)>();
        foreach (var act in acts)
        {
            switch (act.Kind)
            {
                case DeltaHarmonica.Input.ActKind.KeyDown:
                    Check(!keysDown.Contains(act.Key), $"键 {act.Key} 重复按下 @{act.TimeMs:0.0}ms");
                    Check(keysDown.Count == 0, "同时按下了两个音符键", $"@{act.TimeMs:0.0}ms");
                    keysDown.Add(act.Key);
                    keyDownEvents.Add((act.TimeMs, act.Key));
                    break;
                case DeltaHarmonica.Input.ActKind.KeyUp:
                    Check(keysDown.Contains(act.Key), $"键 {act.Key} 未按下就松开 @{act.TimeMs:0.0}ms");
                    keysDown.Remove(act.Key);
                    break;
                case DeltaHarmonica.Input.ActKind.MouseDown:
                    Check(!mouse[act.Mouse], $"鼠标键 {act.Mouse} 重复按下");
                    mouse[act.Mouse] = true;
                    break;
                case DeltaHarmonica.Input.ActKind.MouseUp:
                    Check(mouse[act.Mouse], $"鼠标键 {act.Mouse} 未按下就松开");
                    mouse[act.Mouse] = false;
                    break;
            }
        }

        Check(keyDownEvents.Count == timeline.Notes.Count, "按下次数 = 音符数",
            $"{keyDownEvents.Count} vs {timeline.Notes.Count}");

        // 同键重按必须有间隔
        var tooClose = 0;
        var lastDown = new Dictionary<char, double>();
        foreach (var (time, key) in keyDownEvents)
        {
            if (lastDown.TryGetValue(key, out var prev) && time - prev < 10) tooClose++;
            lastDown[key] = time;
        }
        Check(tooClose == 0, "同键重按间隔 ≥10ms", tooClose + " 处过近");

        // 最关键的顺序约束：每次音符键按下时，修饰键状态必须与指法一致
        var state = new bool[3];
        var noteIndex = 0;
        var mismatch = 0;
        foreach (var act in acts)
        {
            if (act.Kind == DeltaHarmonica.Input.ActKind.MouseDown) state[act.Mouse] = true;
            else if (act.Kind == DeltaHarmonica.Input.ActKind.MouseUp) state[act.Mouse] = false;
            else if (act.Kind == DeltaHarmonica.Input.ActKind.KeyDown)
            {
                var want = timeline.Notes[noteIndex].Fingering;
                var wantLeft = want.OctaveModifier < 0;
                var wantRight = want.OctaveModifier > 0;
                var wantMiddle = want.Sharp;
                if (state[0] != wantLeft || state[2] != wantRight || state[1] != wantMiddle) mismatch++;
                if (act.Key != want.Base.Key) mismatch++;
                noteIndex++;
            }
        }
        Check(mismatch == 0, "按下瞬间的修饰键与键位完全正确", mismatch + " 处不符");

        Check(warnings.Count == 0, "没有时序告警", string.Join(" | ", warnings));
    }

    // ── 7.7 曲库完整性 ────────────────────────────────────────
    // 曲库里的每个文件都必须能被解析出音符。批量入库时最容易出的问题是
    // 个别文件格式不合法或音高全部越界，而它们只会在用户点开时才暴露。
    private static void TestLibrary()
    {
        Console.WriteLine("[7.7] 曲库完整性");

        var root = Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "src", "DeltaHarmonica", "scores");
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root))
        {
            Check(false, "找到曲库目录", root);
            return;
        }

        var files = Directory.GetFiles(root, "*.txt");
        var fail = new List<string>();
        var totalNotes = 0L;
        var badRange = 0;
        foreach (var file in files)
        {
            try
            {
                var parsed = ScoreParser.Parse(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file));
                if (parsed.Score.Notes.Count == 0)
                {
                    fail.Add($"{Path.GetFileName(file)}: 无音符");
                    continue;
                }
                totalNotes += parsed.Score.Notes.Count;
                if (parsed.Score.Notes.Any(n => !HarmonicaMap.IsPlayable(n.Pitch))) badRange++;
            }
            catch (Exception e)
            {
                fail.Add($"{Path.GetFileName(file)}: {e.GetType().Name}");
            }
        }

        Check(files.Length >= 400, $"曲库曲目数 {files.Length}", files.Length.ToString());
        Check(fail.Count == 0, "全部曲谱可解析且非空", string.Join(" | ", fail.Take(5)));
        Check(badRange == 0, "没有曲谱含不可吹的音高", badRange + " 首越界");
        Check(totalNotes > 100_000, $"曲库总音符 {totalNotes}", totalNotes.ToString());
    }

    // ── 7.8 收藏读写 ─────────────────────────────────────────
    private static void TestFavorites()
    {
        Console.WriteLine("[7.8] 收藏");

        var dir = Path.Combine(Path.GetTempPath(), "tdhp-fav-" + Guid.NewGuid().ToString("N")[..8]);
        var path = Path.Combine(dir, "favorites.txt");
        try
        {
            var fav = new DeltaHarmonica.UI.Favorites(path);
            Check(fav.Count == 0, "新建收藏为空");

            Check(fav.Toggle("曲目A"), "首次切换为已收藏");
            Check(fav.Contains("曲目a"), "曲名比对不区分大小写");
            Check(fav.Count == 1, "收藏计数 = 1");

            var reload = new DeltaHarmonica.UI.Favorites(path);
            Check(reload.Contains("曲目A"), "重开程序后收藏仍在");

            Check(!reload.Toggle("曲目A"), "再次切换为取消收藏");
            Check(reload.Count == 0, "取消后计数归零");
            Check(new DeltaHarmonica.UI.Favorites(path).Count == 0, "取消状态已写回文件");

            var pruner = new DeltaHarmonica.UI.Favorites(path);
            pruner.Toggle("还在的曲子");
            pruner.Toggle("已删掉的曲子");
            var removed = pruner.Prune(["还在的曲子"]);
            Check(removed == 1, "失效条目被清理", removed.ToString());
            Check(!pruner.Contains("已删掉的曲子"), "失效曲名不再保留");
            Check(pruner.Contains("还在的曲子"), "有效曲名保留");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录清不掉不影响结论 */ }
        }
    }

    // ── 8. 整曲离线渲染 ───────────────────────────────────────
    private static void TestRenderSong(Score score)
    {
        Console.WriteLine("[8] 整曲渲染");
        var fingering = FingeringOptimizer.Assign(score.Notes);
        var timeline = Timeline.Build(score, fingering);
        var player = new PreviewPlayer();
        player.Load(timeline.Notes, 0);
        player.Play();

        var seconds = timeline.TotalMs / 1000.0 + 0.3;
        var total = (int)(seconds * PreviewPlayer.SampleRate);
        var buffer = new float[total];
        var read = 0;
        while (read < total)
        {
            read += player.Read(buffer, read, Math.Min(4096, total - read));
        }

        var rms = Rms(buffer.Select(x => (double)x).ToArray());
        Check(rms > 0.02, "整曲有声音", rms.ToString("0.0000"));

        // 每个音起音后都要有能量（检测是否有音被吞掉）。采样从 0 秒原录音起播，
        // 开头是自然渐强（前 50ms 本来就轻），所以在起音后 0.22 秒内取最响的 50ms 窗口。
        var missing = 0;
        var minOnset = double.MaxValue;
        foreach (var note in timeline.Notes)
        {
            var start = (int)(note.StartMs / 1000.0 * PreviewPlayer.SampleRate);
            var win = (int)(0.05 * PreviewPlayer.SampleRate);
            var span = (int)(Math.Min(0.22, Math.Max(0.06, note.HoldMs / 1000.0)) * PreviewPlayer.SampleRate);
            var best = 0.0;
            for (var off = 0; off + win <= span; off += win / 5)
            {
                var s0 = start + off;
                var s1 = Math.Min(buffer.Length, s0 + win);
                if (s1 - s0 < win / 2) break;
                var local = 0.0;
                for (var i = s0; i < s1; i++) local += buffer[i] * buffer[i];
                best = Math.Max(best, Math.Sqrt(local / (s1 - s0)));
            }
            minOnset = Math.Min(minOnset, best);
            if (best < 0.002) missing++;
        }
        Check(missing == 0, "每个音起音段都有声音", $"{missing} 个不足，最小 RMS {minOnset:0.0000}");

        // 逐个音核对：渲染出来的音高必须就是谱面上的音高
        var wrongPitch = 0;
        foreach (var note in timeline.Notes.Take(24))
        {
            var offsetMs = Math.Max(15.0, Math.Min(40.0, note.HoldMs * 0.35));
            var windowMs = Math.Max(18.0, Math.Min(70.0, note.HoldMs * 0.5));
            var start = (int)((note.StartMs + offsetMs) / 1000.0 * PreviewPlayer.SampleRate);
            var window = (int)(windowMs / 1000.0 * PreviewPlayer.SampleRate);
            if (start + window >= buffer.Length || note.HoldMs < 30) continue;
            var slice = new double[window];
            for (var i = 0; i < window; i++) slice[i] = buffer[start + i];

            var expectedFreq = HarmonicaMap.Frequency(note.Pitch);
            var bestPitch = note.Pitch;
            var bestPower = -1.0;
            for (var p = note.Pitch - 2; p <= note.Pitch + 2; p++)
            {
                if (!HarmonicaMap.IsPlayable(p)) continue;
                var power = Goertzel(slice, HarmonicaMap.Frequency(p), windowMs / 1000.0);
                if (power > bestPower) { bestPower = power; bestPitch = p; }
            }
            if (bestPitch != note.Pitch) wrongPitch++;
        }
        Check(wrongPitch == 0, "渲染音高与谱面一致", wrongPitch + " 个不符");

        // 音与音之间的留白应该是安静的（gap 生效）
        var noisyGaps = 0;
        for (var i = 0; i < timeline.Notes.Count - 1; i++)
        {
            var gapStart = timeline.Notes[i].EndMs + 5;
            var gapEnd = timeline.Notes[i + 1].StartMs - 8;
            if (gapEnd - gapStart < 12) continue;
            var s0 = (int)(gapStart / 1000.0 * PreviewPlayer.SampleRate);
            var s1 = (int)(gapEnd / 1000.0 * PreviewPlayer.SampleRate);
            if (s1 >= buffer.Length || s1 <= s0) continue;
            var local = 0.0;
            for (var k = s0; k < s1; k++) local += buffer[k] * buffer[k];
            if (Math.Sqrt(local / (s1 - s0)) > 0.03) noisyGaps++;
        }
        Check(noisyGaps == 0, "音间留白安静", noisyGaps + " 处未静音");

        var outPath = Path.Combine(AppContext.BaseDirectory, "render_jiahao.wav");
        WriteWav(outPath, buffer, PreviewPlayer.SampleRate);
        Console.WriteLine($"      RMS {rms:0.000} · 峰值 {buffer.Max(Math.Abs):0.000} · 输出 {outPath}");
    }

    // ── 开发期工具：批量解析曲库 → CSV ────────────────────────
    private static void VerifyScores(string dir, string csvPath)
    {
        var files = Directory.GetFiles(dir, "*.txt").OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("file,ok,bpm,notes,totalBeats,seconds,warnings");
        var fail = 0;
        var totalNotes = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            try
            {
                var text = File.ReadAllText(file);
                var parsed = ScoreParser.Parse(text, Path.GetFileNameWithoutExtension(file));
                var fingering = FingeringOptimizer.Assign(parsed.Score.Notes);
                var timeline = Timeline.Build(parsed.Score, fingering);
                var warn = parsed.Warnings.Concat(timeline.Warnings).ToArray();
                totalNotes += parsed.Score.Notes.Count;
                if (parsed.Score.Notes.Count == 0) fail++;
                sb.AppendLine(string.Join(",",
                    Csv(name), parsed.Score.Notes.Count > 0 ? "1" : "0",
                    parsed.Score.Bpm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                    parsed.Score.Notes.Count,
                    parsed.Score.TotalBeats.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                    (timeline.TotalMs / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                    Csv(string.Join(" | ", warn))));
            }
            catch (Exception e)
            {
                fail++;
                sb.AppendLine($"{Csv(name)},0,0,0,0,0,{Csv(e.GetType().Name + ": " + e.Message)}");
            }
        }
        File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"目录      : {dir}");
        Console.WriteLine($"文件数    : {files.Length}");
        Console.WriteLine($"解析失败  : {fail}");
        Console.WriteLine($"音符合计  : {totalNotes}");
        Console.WriteLine($"输出      : {csvPath}");
    }

    private static string Csv(string value) =>
        value.Contains(',') || value.Contains('"')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    // ── 开发期工具：曲谱 → wav ────────────────────────────────
    private static void DecodeToWav(string src, string dst)
    {
        using var reader = new MediaFoundationReader(src);
        var provider = reader.ToSampleProvider();
        WaveFileWriter.CreateWaveFile16(dst, provider);
        Console.WriteLine($"输入: {reader.WaveFormat}  {reader.TotalTime:mm\\:ss\\.ff}");
        Console.WriteLine($"输出: {dst}");
    }

    private static void RenderScoreToWav(string scorePath, string wavPath)
    {
        var text = File.ReadAllText(scorePath);
        var parsed = ScoreParser.Parse(text, Path.GetFileNameWithoutExtension(scorePath));
        var fingering = FingeringOptimizer.Assign(parsed.Score.Notes);
        var timeline = Timeline.Build(parsed.Score, fingering);

        var player = new PreviewPlayer();
        player.Load(timeline.Notes, 0);
        player.Play();
        var total = (int)((timeline.TotalMs / 1000.0 + 0.3) * PreviewPlayer.SampleRate);
        var buffer = new float[total];
        var read = 0;
        while (read < total) read += player.Read(buffer, read, Math.Min(4096, total - read));
        WriteWav(wavPath, buffer, PreviewPlayer.SampleRate);

        Console.WriteLine($"曲名      : {parsed.Score.Title}");
        Console.WriteLine($"BPM       : {parsed.Score.Bpm:0.##}   音间隔 {parsed.Score.GapMs}ms");
        Console.WriteLine($"音符数    : {parsed.Score.Notes.Count}（时间轴 {timeline.Notes.Count}）");
        Console.WriteLine($"时长      : {timeline.TotalMs / 1000.0:0.0}s");
        Console.WriteLine($"时值集合  : {string.Join(" ", parsed.Score.Notes.Select(x => x.DurationBeat).Distinct().OrderBy(x => x).Select(x => x.ToString("0.###")))}");
        Console.WriteLine($"输出      : {wavPath}（{new FileInfo(wavPath).Length / 1024} KB）");
        foreach (var w in parsed.Warnings.Concat(timeline.Warnings)) Console.WriteLine("提示      : " + w);
    }

    private static void WriteWav(string path, float[] samples, int sampleRate)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        var dataBytes = samples.Length * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);
        foreach (var s in samples)
        {
            writer.Write((short)Math.Clamp((int)(s * 32000), short.MinValue, short.MaxValue));
        }
    }

    // ── 工具 ─────────────────────────────────────────────────
    private static string? FindScore(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "DeltaHarmonica", "scores", name);
            if (File.Exists(candidate)) return candidate;
            var direct = Path.Combine(dir.FullName, "scores", name);
            if (File.Exists(direct)) return direct;
        }
        return null;
    }

    /// <summary>手写一个最小 SMF：4 个四分音符，120BPM。</summary>
    private static byte[] BuildTestMidi()
    {
        var track = new List<byte>();
        void VarInt(int value)
        {
            if (value < 0x80) { track.Add((byte)value); return; }
            var stack = new Stack<byte>();
            stack.Push((byte)(value & 0x7F));
            value >>= 7;
            while (value > 0)
            {
                stack.Push((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            while (stack.Count > 0) track.Add(stack.Pop());
        }

        // tempo 500000us + track name
        VarInt(0); track.AddRange([0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20]);
        var name = Encoding.ASCII.GetBytes("MELODY");
        VarInt(0); track.AddRange([0xFF, 0x03, (byte)name.Length]);
        track.AddRange(name);

        var pitches = new[] { 60, 62, 64, 67 };
        foreach (var pitch in pitches)
        {
            VarInt(0); track.AddRange([0x90, (byte)pitch, 0x60]);
            VarInt(480); track.AddRange([0x80, (byte)pitch, 0x40]);   // 四分音符后松键
        }
        VarInt(0); track.AddRange([0xFF, 0x2F, 0x00]);

        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("MThd"));
        bytes.AddRange([0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0]); // format 0, 1 track, 480 ppq
        bytes.AddRange(Encoding.ASCII.GetBytes("MTrk"));
        var len = track.Count;
        bytes.AddRange([(byte)(len >> 24), (byte)(len >> 16), (byte)(len >> 8), (byte)len]);
        bytes.AddRange(track);
        return bytes.ToArray();
    }
}
