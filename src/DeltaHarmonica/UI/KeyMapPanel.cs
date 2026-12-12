using System.Drawing.Drawing2D;
using DeltaHarmonica.Core;

namespace DeltaHarmonica.UI;

/// <summary>
/// 游戏键位对照表：8 个音符键 × 3 个八度（低 / 中 / 高）。
/// 点一下可以直接试听那个音，用来和游戏里比对音高。
/// </summary>
public sealed class KeyMapPanel : Control
{
    private HarmonicaMap.Fingering? _active;

    public event EventHandler<int>? NoteClicked;

    public KeyMapPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Height = 132;
    }

    public void SetActive(HarmonicaMap.Fingering? fingering)
    {
        _active = fingering;
        Invalidate();
    }

    private static readonly int[] RowOctaves = [1, 0, -1];
    private static readonly string[] RowNames = ["高音 +右键", "中音", "低音 +左键"];

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Backdrop.Paint(g, this, Theme.Panel, 88);

        using var headFont = Theme.Font(8, FontStyle.Bold);
        using var cellFont = Theme.Mono(8, FontStyle.Bold);
        using var nameFont = Theme.Font(8);

        var w = Width;
        var h = Height;
        var headerH = 40;

        // 表头：键位字母
        for (var c = 0; c < HarmonicaMap.BaseKeys.Length; c++)
        {
            var key = HarmonicaMap.BaseKeys[c];
            var colW = w / (float)HarmonicaMap.BaseKeys.Length;
            var rect = new RectangleF(c * colW + 1, 2, colW - 2, 20);
            using var b = new SolidBrush(Theme.PanelAlt);
            g.FillRectangle(b, rect);
            var label = key.Key == ',' ? "," : key.Key.ToString();
            var size = g.MeasureString(label, headFont);
            using var t = new SolidBrush(Theme.Text);
            g.DrawString(label, headFont, t, rect.X + (rect.Width - size.Width) / 2, rect.Y + 2);
        }

        var rowH = (h - headerH) / 3f;
        for (var r = 0; r < 3; r++)
        {
            var oct = RowOctaves[r];
            var y = headerH + r * rowH;

            using var rowNameBrush = new SolidBrush(Theme.TextDim);
            g.DrawString(RowNames[r], nameFont, rowNameBrush, 2, y + 2);

            for (var c = 0; c < HarmonicaMap.BaseKeys.Length; c++)
            {
                var key = HarmonicaMap.BaseKeys[c];
                var pitch = HarmonicaMap.RootMidi + key.Semitone + oct * 12;
                var colW = w / (float)HarmonicaMap.BaseKeys.Length;
                var rect = new RectangleF(c * colW + 1, y + 16, colW - 2, rowH - 19);
                if (rect.Height < 4) continue;

                var playable = HarmonicaMap.IsPlayable(pitch);
                var isActive = _active is not null && _active.Base.Index == c && _active.OctaveModifier == oct;

                using var fill = new SolidBrush(isActive
                    ? Theme.Accent
                    : playable ? Color.FromArgb(38, 39, 42) : Color.FromArgb(26, 27, 29));
                g.FillRectangle(fill, rect);

                if (!playable)
                {
                    using var dim = new SolidBrush(Color.FromArgb(80, 82, 86));
                    var size = g.MeasureString("—", cellFont);
                    g.DrawString("—", cellFont, dim, rect.X + (rect.Width - size.Width) / 2, rect.Y + 1);
                    continue;
                }

                var text = HarmonicaMap.NoteName(pitch);
                var ts = g.MeasureString(text, cellFont);
                using var tb = new SolidBrush(isActive ? Color.FromArgb(12, 16, 12) : Theme.Text);
                g.DrawString(text, cellFont, tb, rect.X + (rect.Width - ts.Width) / 2, rect.Y + 1);
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var headerH = 40;
        var rowH = (Height - headerH) / 3f;
        if (e.Y < headerH) return;
        var r = (int)((e.Y - headerH) / rowH);
        if (r < 0 || r > 2) return;
        var colW = Width / (float)HarmonicaMap.BaseKeys.Length;
        var c = (int)(e.X / colW);
        if (c < 0 || c >= HarmonicaMap.BaseKeys.Length) return;

        var pitch = HarmonicaMap.RootMidi + HarmonicaMap.BaseKeys[c].Semitone + RowOctaves[r] * 12;
        if (!HarmonicaMap.IsPlayable(pitch)) return;
        NoteClicked?.Invoke(this, pitch);
    }
}
