using System.Drawing.Drawing2D;
using DeltaHarmonica.Core;

namespace DeltaHarmonica.UI;

/// <summary>钢琴卷帘式曲谱视图：纵轴是音高（C3–C#6 的 38 个半音），横轴是时间。</summary>
public sealed class NoteStrip : Control
{
    private IReadOnlyList<PlayNote> _notes = [];
    private double _positionMs;
    private double _scrollMs;
    private double _zoom = 150;   // 每秒钟多少像素
    private double _beatMs = 500;
    private double _totalMs;
    private bool _follow = true;

    public event EventHandler<double>? SeekRequested;

    public NoteStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        TabStop = true;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Follow
    {
        get => _follow;
        set { _follow = value; Invalidate(); }
    }

    public void SetScore(IReadOnlyList<PlayNote> notes, double beatMs, double totalMs)
    {
        _notes = notes;
        _beatMs = Math.Max(50, beatMs);
        _totalMs = totalMs;
        _scrollMs = 0;
        _positionMs = 0;

        // 载入时自动缩放到"整首曲子在视野内"
        var totalSec = totalMs / 1000.0;
        if (totalSec > 0.1 && Width > 60)
        {
            _zoom = Math.Clamp((Width - 34) / totalSec, 12, 400);
        }
        Invalidate();
    }

    public void SetPosition(double ms)
    {
        _positionMs = ms;
        if (_follow)
        {
            var visibleMs = Width / (_zoom / 1000.0);
            var lead = visibleMs * 0.62;
            if (ms - _scrollMs > lead) _scrollMs = ms - lead;
            if (_scrollMs < 0) _scrollMs = 0;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Backdrop.Paint(g, this, Theme.Bg, 105);

        var width = Width;
        var height = Height;
        if (width <= 0 || height <= 0) return;

        const int rows = HarmonicaMap.MaxPitch - HarmonicaMap.MinPitch + 1;
        var rowH = height / (float)rows;
        var gutter = 34;
        var plotW = Math.Max(20, width - gutter);
        var pxPerMs = _zoom / 1000.0;
        var visibleMs = plotW / pxPerMs;

        using var rowBrush = new SolidBrush(Color.FromArgb(96, 24, 25, 27));
        using var cLine = new Pen(Color.FromArgb(48, 50, 54));
        using var beatPen = new Pen(Color.FromArgb(34, 36, 39));
        using var barPen = new Pen(Color.FromArgb(44, 46, 50));

        // 行底纹：黑键行更暗，C 行画分隔线
        for (var i = 0; i < rows; i++)
        {
            var pitch = HarmonicaMap.MaxPitch - i;
            var pc = ((pitch % 12) + 12) % 12;
            var isBlack = pc is 1 or 3 or 6 or 8 or 10;
            if (isBlack)
            {
                g.FillRectangle(rowBrush, 0, i * rowH, width, rowH);
            }
            if (pc == 0)
            {
                g.DrawLine(cLine, 0, i * rowH, width, i * rowH);
            }
        }

        if (_notes.Count == 0)
        {
            using var hint = new SolidBrush(Theme.TextDim);
            using var hf = Theme.Font(10);
            g.DrawString("在左侧选一首曲子，或导入 MIDI / 曲谱文本", hf, hint, 18, 18);
            return;
        }

        // 时间网格（每拍一条细线，每 4 拍一条粗线）
        var firstBeat = Math.Floor(_scrollMs / _beatMs);
        var beatsVisible = visibleMs / _beatMs;
        for (var b = 0; b <= beatsVisible + 1; b++)
        {
            var beatIndex = firstBeat + b;
            if (beatIndex < 0) continue;
            var x = (float)((beatIndex * _beatMs - _scrollMs) * pxPerMs);
            if (x < -2 || x > plotW + 2) continue;
            var isBar = ((int)beatIndex) % 4 == 0;
            g.DrawLine(isBar ? barPen : beatPen, x, 0, x, height);
        }

        // 音符
        using var edgePen = new Pen(Color.FromArgb(16, 17, 19), 1);
        using var labelBrush = new SolidBrush(Color.FromArgb(20, 21, 23));
        using var keyFont = Theme.Font(7.5f, FontStyle.Bold);
        var currentIndex = Timeline.IndexAt(_notes, _positionMs);

        for (var i = 0; i < _notes.Count; i++)
        {
            var note = _notes[i];
            var x1 = (note.StartMs - _scrollMs) * pxPerMs;
            var x2 = x1 + Math.Max(note.HoldMs, 6) * pxPerMs;
            if (x2 < -4 || x1 > plotW + 4) continue;

            var row = HarmonicaMap.MaxPitch - note.Pitch;
            var y = row * rowH + rowH * 0.12f;
            var h = Math.Max(3f, rowH - rowH * 0.24f);
            var rect = new RectangleF((float)x1, y, Math.Max(3f, (float)(x2 - x1)), h);

            var baseColor = Theme.RegisterColor(note.Pitch);
            var isCurrent = i == currentIndex && _positionMs >= note.StartMs && _positionMs < note.EndWithTailMs;
            using var fill = new SolidBrush(isCurrent ? Color.White : baseColor);
            g.FillRectangle(fill, rect);
            g.DrawRectangle(edgePen, rect.X, rect.Y, rect.Width, rect.Height);

            if (rect.Width > 30 && h > 10)
            {
                var label = note.Fingering.KeyDisplay + note.Fingering.ModifierLabel;
                g.DrawString(label, keyFont, labelBrush, rect.X + 3, rect.Y - 0.5f);
            }
        }

        // 播放头
        var headX = (float)((_positionMs - _scrollMs) * pxPerMs);
        if (headX >= -2 && headX <= plotW + 2)
        {
            using var headPen = new Pen(Theme.Accent, 1.6f);
            g.DrawLine(headPen, headX, 0, headX, height);
        }

        // 右侧音高刻度（独立区域，不压住音符）
        using var gutterBrush = new SolidBrush(Theme.Panel);
        g.FillRectangle(gutterBrush, plotW, 0, width - plotW, height);
        using var gutterLine = new Pen(Theme.Border);
        g.DrawLine(gutterLine, plotW, 0, plotW, height);

        using var axisBrush = new SolidBrush(Color.FromArgb(190, 205, 217, 227));
        using var axisFont = Theme.Mono(7f);
        for (var i = 0; i < rows; i++)
        {
            var pitch = HarmonicaMap.MaxPitch - i;
            var pc = ((pitch % 12) + 12) % 12;
            if (pc != 0) continue;
            var text = HarmonicaMap.NoteName(pitch);
            var size = g.MeasureString(text, axisFont);
            g.DrawString(text, axisFont, axisBrush, plotW + ((width - plotW) - size.Width) / 2, i * rowH);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var pxPerMs = _zoom / 1000.0;
        var ms = _scrollMs + e.X / pxPerMs;
        if (ms < 0) ms = 0;
        if (_totalMs > 0 && ms > _totalMs) ms = _totalMs;
        _positionMs = ms;
        Invalidate();
        SeekRequested?.Invoke(this, ms);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0)
        {
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), 12, 900);
        }
        else
        {
            _scrollMs -= e.Delta / 120.0 * 240;
            if (_scrollMs < 0) _scrollMs = 0;
        }
        Invalidate();
    }
}
