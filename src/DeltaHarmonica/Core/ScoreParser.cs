using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DeltaHarmonica.Core;

/// <summary>
/// 曲谱文本解析器。
///
/// 支持两种音符写法（可在同一个文件里混用，按字符逐字识别）：
///
///  1) 数字简谱（推荐，与 hcst06/NoctReed 的约定一致）
///       1..7   中音区 do..si        8 或 i   该音区的高音 do（= 1'）
///       #4 / b7  升 / 降半音        0        休止
///       '  升八度（可叠加）          ,        降八度（可叠加）
///       _  时值减半（可叠加）        .        附点（×1.5）
///       -  延长一拍（可叠加）
///
///  2) 按键谱（与社区流传的"电脑版 CJK 键位谱"一致）
///       Z X C V B N M ,   →  1 2 3 4 5 6 7 高音1
///       #  升半音     &gt; 升八度     &lt; 降八度     -/_ 同数字谱
///
/// 文件头：@format / @title / @bpm / @gap / @note，与正文之间用空行分隔。
/// `@source` 是可选字段，旧曲谱里有，现在生成的曲谱不再写入。
/// 文件名里的 "bpm150" 也会被识别。
/// </summary>
public static class ScoreParser
{
    public sealed class Result
    {
        public required Score Score { get; init; }
        public List<string> Warnings { get; } = [];
    }

    private static readonly Regex FileBpm = new(@"bpm\s*[=:_-]?\s*(\d{2,3})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HeaderLine = new(@"^@?([A-Za-z_]+)\s*=\s*(.*)$", RegexOptions.Compiled);

    public static Result Parse(string text, string? fallbackTitle = null)
    {
        var warnings = new List<string>();
        var score = new Score { Title = string.IsNullOrWhiteSpace(fallbackTitle) ? "未命名" : fallbackTitle!.Trim() };

        // 兼容 UTF-8 BOM 与 CRLF
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');

        var lines = text.Split('\n');
        var bodyLineIndex = 0;
        var headerSeen = false;
        double headerBpm = 0;
        var fileBpm = fallbackTitle is null ? 0 : DetectFileBpm(fallbackTitle);

        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var line = raw.Trim();
            if (line.Length == 0)
            {
                if (headerSeen) { bodyLineIndex = i + 1; }
                continue;
            }

            if (line.StartsWith('@') || HeaderLine.IsMatch(line))
            {
                var m = HeaderLine.Match(line);
                if (!m.Success) break;
                var key = m.Groups[1].Value.Trim().ToLowerInvariant();
                var value = m.Groups[2].Value.Trim();
                headerSeen = true;
                bodyLineIndex = i + 1;

                switch (key)
                {
                    case "format":
                        score.Format = value;
                        break;
                    case "title":
                        if (!string.IsNullOrWhiteSpace(value)) score.Title = value;
                        break;
                    case "bpm":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b >= 20 && b <= 600)
                        {
                            headerBpm = b;
                        }
                        else warnings.Add($"文件头 BPM 无法识别：{value}");
                        break;
                    case "gap":
                        if (int.TryParse(value, out var g) && g >= 0 && g <= 5000) score.GapMs = g;
                        else warnings.Add($"文件头 gap 无法识别：{value}");
                        break;
                    case "source":
                        score.SourceNote = value;
                        break;
                }
                continue;
            }

            // 第一个非文件头、非空行 → 正文开始
            bodyLineIndex = i;
            break;
        }

        if (headerBpm > 0) score.Bpm = headerBpm;
        else if (fileBpm > 0)
        {
            score.Bpm = fileBpm;
            warnings.Add($"未指定 @bpm，使用文件名中的 {fileBpm:0} BPM");
        }
        else
        {
            score.Bpm = 120;
            warnings.Add("未指定 @bpm，暂用 120 BPM（可在界面调整）");
        }

        var body = string.Join("\n", lines.Skip(bodyLineIndex));
        ScanBody(body, score, warnings);
        score.Sort();

        if (score.Notes.Count == 0) warnings.Add("曲谱里没有解析出任何音符");
        var result = new Result { Score = score };
        result.Warnings.AddRange(warnings);
        return result;
    }

    private static double DetectFileBpm(string fileName)
    {
        var m = FileBpm.Match(fileName);
        if (m.Success && double.TryParse(m.Groups[1].Value, out var v) && v >= 20 && v <= 600) return v;
        return 0;
    }

    private static void ScanBody(string body, Score score, List<string> warnings)
    {
        var beat = 0.0;
        var i = 0;
        var unknown = new List<string>();

        while (i < body.Length)
        {
            var c = body[i];

            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '|') { i++; continue; }
            if (c == '/' && i + 1 < body.Length && body[i + 1] == '/')
            {
                while (i < body.Length && body[i] != '\n') i++;
                continue;
            }
            if (c == '$')
            {
                while (i < body.Length && body[i] != '\n') i++;
                continue;
            }

            var start = i;

            // ---- 变音记号前缀 ----
            var accidental = 0;
            var prefixLoop = true;
            while (prefixLoop && i < body.Length)
            {
                switch (body[i])
                {
                    case '#':
                    case '＃':
                        accidental += 1; i++; break;
                    case '♭':
                        accidental -= 1; i++; break;
                    case 'b' when i + 1 < body.Length && (char.IsDigit(body[i + 1]) || body[i + 1] == 'i'):
                        accidental -= 1; i++; break;
                    default:
                        prefixLoop = false; break;
                }
            }

            if (i >= body.Length) break;

            var pc = body[i];
            var isKeyMode = false;
            var isRest = false;
            var degree = 0;
            HarmonicaMap.BaseKey? baseKey = null;

            if (pc == '0')
            {
                isRest = true;
            }
            else if (pc >= '1' && pc <= '7')
            {
                degree = pc - '0';
            }
            else if (pc == '8')
            {
                degree = 8;
            }
            else if (pc is 'i' or 'I')
            {
                degree = 8;
            }
            else if (pc is 'Z' or 'X' or 'C' or 'V' or 'B' or 'N' or 'M' or ',')
            {
                baseKey = HarmonicaMap.FindKey(pc);
                isKeyMode = true;
            }
            else
            {
                // 无法识别 → 跳到下一个空白
                while (i < body.Length && !char.IsWhiteSpace(body[i])) i++;
                var token = body[start..i];
                if (token.Length > 0 && unknown.Count < 6) unknown.Add(token);
                continue;
            }

            i++; // 吃掉音高字符

            // ---- 后缀：八度 / 时值 / 延长 ----
            var octShift = 0;
            var durMul = 1.0;
            var addBeats = 0.0;
            var dotted = false;

            while (i < body.Length)
            {
                var s = body[i];
                if (s == '_') { durMul *= 0.5; i++; continue; }
                if (s == '.') { if (!dotted) { durMul *= 1.5; dotted = true; } i++; continue; }
                if (s == '-') { addBeats += 1.0; i++; continue; }
                if (!isKeyMode && (s == '\'' || s == '^')) { octShift++; i++; continue; }
                if (!isKeyMode && s == ',') { octShift--; i++; continue; }
                if (isKeyMode && s == '>') { octShift++; i++; continue; }
                if (isKeyMode && s == '<') { octShift--; i++; continue; }
                break;
            }

            var dur = durMul + addBeats;
            if (dur <= 0) dur = 1.0;

            if (isRest)
            {
                beat += dur;
                continue;
            }

            int pitch;
            if (isKeyMode && baseKey is not null)
            {
                pitch = HarmonicaMap.RootMidi + baseKey.Semitone + octShift * 12 + accidental;
            }
            else
            {
                pitch = HarmonicaMap.RootMidi + HarmonicaMap.DegreeToSemitone(degree) + octShift * 12 + accidental;
            }

            if (!HarmonicaMap.IsPlayable(pitch))
            {
                var folded = HarmonicaMap.FoldOctave(pitch);
                if (folded == 0)
                {
                    warnings.Add($"{HarmonicaMap.NoteName(pitch)} 超出可吹音域且无法折叠，已跳过");
                    beat += dur;
                    continue;
                }
                warnings.Add($"{HarmonicaMap.NoteName(pitch)} 超出可吹音域，已按八度折叠为 {HarmonicaMap.NoteName(folded)}");
                pitch = folded;
            }

            score.Notes.Add(new ScoreNote { StartBeat = beat, DurationBeat = dur, Pitch = pitch });
            beat += dur;
        }

        if (unknown.Count > 0)
        {
            warnings.Add("无法识别的记号已忽略：" + string.Join(" ", unknown));
        }
    }
}
