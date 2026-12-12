using DeltaHarmonica.Core;

namespace DeltaHarmonica.UI;

/// <summary>MIDI 导入时的音轨选择 / 速度 / 移调。</summary>
public sealed class MidiTrackDialog : Form
{
    private readonly ListBox _list;
    private readonly NumericUpDown _numBpm;
    private readonly NumericUpDown _numTranspose;
    private readonly Label _lblInfo;

    public int SelectedTrack => Math.Max(0, _list.SelectedIndex);
    public double Bpm => (double)_numBpm.Value;
    public int Transpose => (int)_numTranspose.Value;

    public MidiTrackDialog(MidiSong song, string fileName)
    {
        Text = "选择 MIDI 音轨 · " + fileName;
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.Font(9);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 470);

        var head = new Label
        {
            Text = "口琴一次只能发一个音，所以导入时必须选一条音轨并拉成单声部。\n同一起音的和弦会取最高音，重叠处截断。",
            Location = new Point(16, 12),
            Size = new Size(528, 40),
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8.5f),
        };

        _list = new ListBox
        {
            Location = new Point(16, 56),
            Size = new Size(528, 268),
            BackColor = Color.FromArgb(24, 25, 27),
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
            IntegralHeight = false,
        };
        foreach (var track in song.Tracks)
        {
            _list.Items.Add(track.NoteCount == 0
                ? $"{track.Index}: {track.Name} · 无音符"
                : $"{track.Index}: {(string.IsNullOrWhiteSpace(track.Name) ? "(未命名)" : track.Name)} · {track.NoteCount} 音 · " +
                  $"{HarmonicaMap.NoteName(track.MinPitch)}–{HarmonicaMap.NoteName(track.MaxPitch)} · " +
                  $"平均 {track.AvgDurationMs:0}ms");
        }
        var suggested = song.SuggestTrack();
        if (suggested >= 0 && suggested < _list.Items.Count) _list.SelectedIndex = suggested;

        var lblBpm = new Label
        {
            Text = "BPM",
            Location = new Point(16, 340),
            AutoSize = true,
            ForeColor = Theme.TextDim,
        };
        _numBpm = new NumericUpDown
        {
            Location = new Point(56, 336),
            Width = 72,
            Minimum = 20,
            Maximum = 600,
            Value = (decimal)Math.Clamp(Math.Round(song.InitialBpm), 20, 600),
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };

        var lblTr = new Label
        {
            Text = "移调（半音）",
            Location = new Point(146, 340),
            AutoSize = true,
            ForeColor = Theme.TextDim,
        };
        _numTranspose = new NumericUpDown
        {
            Location = new Point(232, 336),
            Width = 64,
            Minimum = -24,
            Maximum = 24,
            Value = 0,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };

        _lblInfo = new Label
        {
            Text = "可吹音域 C3–C#6（MIDI 48–85），超出的音会按八度折叠或舍弃。",
            Location = new Point(16, 368),
            Size = new Size(528, 20),
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8f),
        };

        var ok = new Button
        {
            Text = "导入这条音轨",
            Location = new Point(330, 402),
            Size = new Size(140, 36),
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Accent,
            ForeColor = Color.FromArgb(12, 16, 12),
            Font = Theme.Font(9.5f, FontStyle.Bold),
        };
        ok.FlatAppearance.BorderSize = 0;

        var cancel = new Button
        {
            Text = "取消",
            Location = new Point(478, 402),
            Size = new Size(70, 36),
            DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            Font = Theme.Font(9.5f),
        };
        cancel.FlatAppearance.BorderSize = 0;

        Controls.AddRange([head, _list, lblBpm, _numBpm, lblTr, _numTranspose, _lblInfo, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }
}
