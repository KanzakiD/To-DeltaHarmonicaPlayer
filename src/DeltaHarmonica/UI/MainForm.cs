using System.Runtime.InteropServices;
using DeltaHarmonica.Audio;
using DeltaHarmonica.Core;
using DeltaHarmonica.Input;

namespace DeltaHarmonica.UI;

public sealed class MainForm : Form
{
    private const int WmHotkey = 0x0312;
    private const int HkStart = 0x2001;
    private const int HkStop = 0x2002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly AudioOutput _audio = new();
    private readonly GamePlayer _game = new();
    private readonly List<LibItem> _items = [];      // 当前列表里显示的（过滤后）
    private readonly List<LibItem> _allItems = [];   // 曲库全量
    private readonly Favorites _favorites = new();
    private TextBox _search = null!;
    private Button _chipAll = null!;
    private Button _chipFav = null!;
    private DarkScrollBar _listScroll = null!;
    private bool _favOnly;
    private const int FavStarWidth = 36;

    // 顶栏标识的位置与尺寸，96 DPI 下的设计值，绘制时按实际 DPI 换算
    private const int TopBarMarkX = 16;
    private const int TopBarMarkSize = 36;

    // 列表绘制用的共享对象。只读使用，不要 Dispose，也不要改颜色
    private static readonly SolidBrush _brushSelectedRow = new(Color.FromArgb(72, 44, 46, 50));
    private static readonly SolidBrush _brushAccent = new(Theme.Accent);
    private const TextFormatFlags _textFlags = TextFormatFlags.Left | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;

    private const TextFormatFlags _starFlags = TextFormatFlags.HorizontalCenter |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };

    private Score _score = new();
    private TimelineResult _timeline = new();
    private FingeringResult _fingering = new();
    private int _transpose;
    private bool _suppressUi;
    private bool _previewing;


    private bool _paused;
    private string _scoresRoot = "";
    private BackgroundSettings _appearance = new();
    private BackgroundArt? _background;

    private HotkeySettings _hotkeys = new();
    private Button _btnHotkeyStart = null!;
    private Button _btnHotkeyStop = null!;

    private Panel _panelLeft = null!;
    private Panel _panelRight = null!;
    private Panel _centerHeader = null!;
    private Panel _transport = null!;

    private CaptionPanel _topBar = null!;
    private Rectangle _rectMin;
    private Rectangle _rectMax;
    private Rectangle _rectClose;
    private int _hoverChrome = -1;
    private int _pressChrome = -1;
    private static readonly Font ChromeGlyphFont = new("Segoe MDL2 Assets", 9f);

    private LibraryListView _songList = null!;
    private NoteStrip _strip = null!;
    private KeyMapPanel _keymap = null!;
    private Label _lblTitle = null!;
    private Label _lblMeta = null!;
    private Label _lblWarn = null!;
    private Label _lblTime = null!;
    private Label _lblState = null!;
    private TextBox _log = null!;
    private Button _btnPlay = null!;
    private Button _btnPreviewStop = null!;
    private Button _btnGame = null!;
    private Button _btnGameStop = null!;
    private NumericUpDown _numBpm = null!;
    private NumericUpDown _numGap = null!;
    private NumericUpDown _numTranspose = null!;
    private NumericUpDown _numCountdown = null!;
    private CheckBox _chkLoop = null!;
    private CheckBox _chkDry = null!;
    private CheckBox _chkHotkey = null!;
    private SliderRow _trkVolume = null!;
    private SliderRow _trkBright = null!;
    private SliderRow _trkBreath = null!;
    private SliderRow _trkVibrato = null!;

    public MainForm()
    {
        Theme.InitFonts();
        _appearance = BackgroundSettings.Load();
        _hotkeys = HotkeySettings.Load();
        _background = BackgroundArt.TryLoad(_appearance.ResolveImagePath(), _appearance);
        Backdrop.SetArt(_background, this);
        Backdrop.Changed += (_, _) =>
        {
            if (!IsDisposed) Invalidate(true);
        };

        Text = "三角洲口琴播放器";
        Icon = AppIcon.Window;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Font(9);
        StartPosition = FormStartPosition.CenterScreen;
        // 系统标题栏已裁掉，窗口外框就是客户区，所以按外框给尺寸
        Size = new Size(1260, 800);
        MinimumSize = new Size(980, 620);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;
        DoubleBuffered = true;

        BuildUi();
        UpdateHotkeyUi();
        ApplyPaletteToPanels();
        ApplySynthSettings();   // 让滑块初值和合成参数保持一致，避免"界面看着 15、实际还在用旧值"

        _scoresRoot = ResolveScoresRoot();
        ReloadLibrary();

        _timer.Tick += Timer_Tick;
        _timer.Start();

        _game.Log += AppendLog;
        _game.Finished += () =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                _btnGame.Enabled = true;
                _btnGameStop.Enabled = false;
                UpdateStateLabel();
            }));
        };

        _audio.Player.Finished += () =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(OnPreviewFinished));
        };

        Load += (_, _) =>
        {
            RegisterHotkeys();
            UpdateStateLabel();
            AppendLog($"曲谱目录：{_scoresRoot}");
            if (!_audio.Available) AppendLog("未找到可用音频设备，试听将没有声音（演奏功能不受影响）");
            var builtInIndex = _items.FindIndex(x => x.Title.StartsWith("嘉豪小曲", StringComparison.Ordinal));
            if (builtInIndex >= 0) _songList.SelectedIndex = builtInIndex;
            else if (_items.Count > 1) _songList.SelectedIndex = 1;
            SyncListScroll();   // 构造期还没有窗口句柄，滚动条区间要在这里补一次
            // 启动自检（放在载入默认曲谱之后统计）：必须是 0。
            // 非 0 说明程序在没演奏的情况下碰了系统键鼠，桌面会冒出右键菜单。
            AppendLog($"启动完成，键鼠注入计数 = {InputSender.SentCount}");
        };

        FormClosing += (_, _) =>
        {
            UnregisterHotkeys();
            _timer.Stop();
            _game.Stop();
            _audio.Dispose();
            Backdrop.SetArt(null, this);
        };
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Backdrop.Paint(e.Graphics, this, Theme.Bg);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    // ────────────────────────────── UI ──────────────────────────────

    private void BuildUi()
    {
        var top = BuildTopBar();
        var left = BuildLeftPanel();
        var right = BuildRightPanel();
        var center = BuildCenter();

        Controls.Add(center);
        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(top);
    }

    private Panel BuildTopBar()
    {
        // 系统标题栏已经裁掉，这条顶栏就是标题栏：拖动、双击最大化都靠它，
        // 所以用 CaptionPanel 把命中测试让给窗体
        var panel = new CaptionPanel
        {
            Dock = DockStyle.Top,
            Height = 58,
            Tint = Theme.Panel,
            TintAlpha = 198,
            Padding = new Padding(16, 0, 16, 0),
        };
        _topBar = panel;

        var title = new CaptionLabel
        {
            Text = "TO系列-三角洲口琴播放器",
            Font = Theme.Font(13, FontStyle.Bold),
            ForeColor = Theme.Accent,
            AutoSize = true,
            Location = new Point(TopBarMarkX + TopBarMarkSize + 10, 9),
        };
        var sub = new CaptionLabel
        {
            Text = "MIDI → 游戏键位 → 自实现合成试听 · 严格按 C3–C#6 全半音键位映射",
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextDim,
            AutoSize = true,
            Location = new Point(TopBarMarkX + TopBarMarkSize + 11, 33),
        };

        _lblState = new CaptionLabel
        {
            Text = "",
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextDim,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
            Height = 58,
            Width = 360,
        };

        panel.Controls.Add(_lblState);
        panel.Controls.Add(title);
        panel.Controls.Add(sub);
        panel.Resize += (_, _) => LayoutTopBar();
        LayoutTopBar();

        // 标识与窗口按钮都画在玻璃面板上：子控件做透明底会闪，画在旁边一层没有这个问题
        panel.Paint += (_, e) =>
        {
            var size = AppIcon.Scale(e.Graphics, TopBarMarkSize);
            var x = AppIcon.Scale(e.Graphics, TopBarMarkX);
            AppIcon.Draw(e.Graphics, new Rectangle(x, (panel.Height - size) / 2, size, size));
            DrawChromeButtons(e.Graphics);
        };
        return panel;
    }

    /// <summary>顶栏右侧三枚窗口按钮靠右对齐；状态文字排在按钮左边，右对齐收口。</summary>
    private void LayoutTopBar()
    {
        if (_topBar is null) return;

        const int btnWidth = 34;
        const int btnHeight = 26;
        const int gap = 2;
        const int margin = 8;
        const int stateWidth = 360;

        var y = (_topBar.Height - btnHeight) / 2;
        var closeX = Math.Max(margin, _topBar.Width - margin - btnWidth);
        _rectClose = new Rectangle(closeX, y, btnWidth, btnHeight);
        _rectMax = new Rectangle(closeX - gap - btnWidth, y, btnWidth, btnHeight);
        _rectMin = new Rectangle(_rectMax.Left - gap - btnWidth, y, btnWidth, btnHeight);
        _lblState.Bounds = new Rectangle(
            Math.Max(0, _rectMin.Left - 12 - stateWidth), 0, stateWidth, _topBar.Height);
    }

    /// <summary>
    /// 三枚窗口按钮画在顶栏上，不做成子控件：按钮子窗口没法真正透明，
    /// 在带背景图的玻璃层上会露出三块实心色块。命中测试交给窗体，点击在这里判定。
    /// </summary>
    private void DrawChromeButtons(Graphics g)
    {
        DrawChromeButton(g, _rectMin, "\uE921", 0, false);
        DrawChromeButton(g, _rectMax,
            WindowState == FormWindowState.Maximized ? "\uE923" : "\uE922", 1, false);
        DrawChromeButton(g, _rectClose, "\uE8BB", 2, true);
    }

    private void DrawChromeButton(Graphics g, Rectangle rect, string glyph, int index, bool isClose)
    {
        if (rect.IsEmpty) return;
        var hover = _hoverChrome == index;
        var press = _pressChrome == index;

        if (hover || press)
        {
            var fill = isClose
                ? (press ? Color.FromArgb(160, 32, 20) : Color.FromArgb(196, 43, 28))
                : (press ? Color.FromArgb(36, 38, 42) : Color.FromArgb(48, 50, 55));
            using var brush = new SolidBrush(fill);
            g.FillRectangle(brush, rect);
        }

        TextRenderer.DrawText(g, glyph, ChromeGlyphFont, rect,
            hover || press ? Color.White : Color.FromArgb(214, 216, 220),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private int ChromeButtonAt(Point clientPoint)
    {
        if (_rectMin.Contains(clientPoint)) return 0;
        if (_rectMax.Contains(clientPoint)) return 1;
        if (_rectClose.Contains(clientPoint)) return 2;
        return -1;
    }

    private void RunChromeAction(int index)
    {
        switch (index)
        {
            case 0: WindowState = FormWindowState.Minimized; break;
            case 1: ToggleMaximize(); break;
            case 2: Close(); break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var index = ChromeButtonAt(e.Location);
        if (index != _hoverChrome)
        {
            _hoverChrome = index;
            Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
            _topBar.Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hoverChrome >= 0)
        {
            _hoverChrome = -1;
            Cursor = Cursors.Default;
            _topBar.Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        var index = ChromeButtonAt(e.Location);
        if (index >= 0)
        {
            _pressChrome = index;
            _topBar.Invalidate();
            return;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_pressChrome >= 0)
        {
            var index = _pressChrome;
            _pressChrome = -1;
            _topBar.Invalidate();
            if (ChromeButtonAt(e.Location) == index) RunChromeAction(index);
            return;
        }
        base.OnMouseUp(e);
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // 最大化/还原后按钮图形要跟着换，顶栏也要按新宽度重排
        if (_topBar is not null && _topBar.IsHandleCreated)
        {
            LayoutTopBar();
            _topBar.Invalidate();
        }
    }

    private static Point ScreenPointOf(IntPtr lParam)
    {
        var v = lParam.ToInt64();
        return new Point(unchecked((short)(v & 0xFFFF)), unchecked((short)((v >> 16) & 0xFFFF)));
    }

    /// <summary>
    /// 边缘优先给缩放，其余顶栏高度内给标题栏（可拖动、双击最大化、右键系统菜单）。
    /// 返回 0 表示按默认处理。
    /// </summary>
    private int ChromeHitTest(Point screen)
    {
        var p = PointToClient(screen);

        if (WindowState == FormWindowState.Normal)
        {
            var grip = WindowChrome.GripSize;
            var client = ClientRectangle;
            var onLeft = p.X < grip;
            var onRight = p.X >= client.Width - grip;
            var onTop = p.Y < grip;
            var onBottom = p.Y >= client.Height - grip;

            if (onTop && onLeft) return WindowChrome.HtTopLeft;
            if (onTop && onRight) return WindowChrome.HtTopRight;
            if (onBottom && onLeft) return WindowChrome.HtBottomLeft;
            if (onBottom && onRight) return WindowChrome.HtBottomRight;
            if (onTop) return WindowChrome.HtTop;
            if (onBottom) return WindowChrome.HtBottom;
            if (onLeft) return WindowChrome.HtLeft;
            if (onRight) return WindowChrome.HtRight;
        }

        if (_topBar is not null && p.Y >= 0 && p.Y < _topBar.Bottom)
        {
            // 按钮区域要收客户端消息，不能算成标题栏
            if (ChromeButtonAt(p) >= 0) return WindowChrome.HtClient;
            return WindowChrome.HtCaption;
        }
        return 0;
    }

    private Panel BuildLeftPanel()
    {
        var panel = new GlassPanel
        {
            Dock = DockStyle.Left,
            Width = 306,
            Tint = Theme.Panel,
            TintAlpha = 180,
            Padding = new Padding(12, 8, 12, 10),
        };
        _panelLeft = panel;

        var head = new Label
        {
            Text = "曲库",
            Dock = DockStyle.Top,
            Height = 26,
            Font = Theme.Font(10, FontStyle.Bold),
            ForeColor = Theme.Text,
        };

        _search = new TextBox
        {
            Dock = DockStyle.Fill,
            Height = 26,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            Font = Theme.Font(9f),
            PlaceholderText = "搜索曲名或作者",
        };
        _search.TextChanged += (_, _) => ApplyFilter();
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (_items.Count > 0) _songList.SelectedIndex = 0;
        };

        // 搜索框右侧的两个视图选项。「全部」与「★ 收藏」并排显示，当前项高亮，
        // 单选语义：不需要用户去猜"再点一下会回到哪里"。
        // Dock 顺序：后加入的先占位，所以按「搜索 → 间隙 → 全部 → 间隙 → 收藏」加入，
        // 收藏落在最右。
        _chipFav = MakeButton("★ 0", 0, 0, 56, 26);
        _chipFav.Dock = DockStyle.Right;
        _chipFav.Font = Theme.Font(8.5f, FontStyle.Bold);
        _chipFav.Click += (_, _) => SetFavoritesOnly(true);

        var chipGap = new TransparentPanel { Dock = DockStyle.Right, Width = 4 };

        _chipAll = MakeButton("全部", 0, 0, 48, 26);
        _chipAll.Dock = DockStyle.Right;
        _chipAll.Font = Theme.Font(8.5f, FontStyle.Bold);
        _chipAll.Click += (_, _) => SetFavoritesOnly(false);

        // 未选中的格子必须有描边，否则深色底和面板同色，只剩悬空的文字，看不出可以点
        foreach (var chip in new[] { _chipAll, _chipFav }) chip.FlatAppearance.BorderSize = 1;

        var searchGap = new TransparentPanel { Dock = DockStyle.Right, Width = 4 };

        var searchRow = new TransparentPanel { Dock = DockStyle.Top, Height = 26 };
        searchRow.Controls.Add(_search);
        searchRow.Controls.Add(searchGap);
        searchRow.Controls.Add(_chipAll);
        searchRow.Controls.Add(chipGap);
        searchRow.Controls.Add(_chipFav);

        var buttons = new TransparentPanel { Dock = DockStyle.Bottom, Height = 88 };
        var btnMidi = MakeButton("导入 MIDI", 0, 4, 130, 34);
        btnMidi.Click += (_, _) => ImportMidi();
        var btnText = MakeButton("导入曲谱", 138, 4, 130, 34);
        btnText.Click += (_, _) => ImportScoreText();
        var btnFolder = MakeButton("打开曲谱目录", 0, 46, 130, 34);
        btnFolder.Click += (_, _) => OpenScoresFolder();
        var btnRefresh = MakeButton("刷新", 138, 46, 130, 34);
        btnRefresh.Click += (_, _) => ReloadLibrary();
        buttons.Controls.AddRange([btnMidi, btnText, btnFolder, btnRefresh]);

        _songList = new LibraryListView { Dock = DockStyle.Fill };
        _songList.RowPainter = PaintSongRow;
        _songList.StarClicked += ToggleFavorite;
        _songList.ScrollChanged += (_, _) => SyncListScroll();
        _songList.Resize += (_, _) => SyncListScroll();
        _songList.SelectionChanged += (_, _) =>
        {
            SyncListScroll();
            if (_suppressUi) return;
            if (_songList.SelectedIndex < 0 || _songList.SelectedIndex >= _items.Count) return;
            LoadItem(_items[_songList.SelectedIndex]);
        };

        _listScroll = new DarkScrollBar { Dock = DockStyle.Right };
        _listScroll.Scrolled += (_, _) => ApplyPendingScroll();

        var listHost = new TransparentPanel { Dock = DockStyle.Fill };
        listHost.Controls.Add(_songList);
        listHost.Controls.Add(_listScroll);

        var spacer = new Panel { Dock = DockStyle.Top, Height = 4 };

        panel.Controls.Add(listHost);
        panel.Controls.Add(buttons);
        panel.Controls.Add(searchRow);
        panel.Controls.Add(spacer);
        panel.Controls.Add(head);
        return panel;
    }

    private Panel BuildCenter()
    {
        var panel = new GlassPanel
        {
            Dock = DockStyle.Fill,
            Tint = Theme.Bg,
            TintAlpha = 0,
            Padding = new Padding(0),
        };

        var header = new GlassPanel
        {
            Dock = DockStyle.Top,
            Height = 84,
            Tint = Theme.Bg,
            TintAlpha = 100,
            Padding = new Padding(16, 8, 16, 0),
        };
        _centerHeader = header;
        _lblTitle = new Label
        {
            Text = "未载入曲谱",
            Font = Theme.Font(12.5f, FontStyle.Bold),
            ForeColor = Theme.Text,
            AutoSize = true,
            Location = new Point(16, 6),
        };
        _lblMeta = new Label
        {
            Text = "",
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextDim,
            AutoSize = true,
            Location = new Point(17, 32),
        };
        _lblWarn = new Label
        {
            Text = "",
            Font = Theme.Font(8f),
            ForeColor = Theme.Warn,
            AutoSize = false,
            Height = 18,
            Width = 700,
            Location = new Point(17, 56),
            AutoEllipsis = true,
        };
        header.Controls.AddRange([_lblTitle, _lblMeta, _lblWarn]);

        var transport = BuildTransport();

        _strip = new NoteStrip { Dock = DockStyle.Fill };
        _strip.SeekRequested += (_, ms) =>
        {
            if (_timeline.Notes.Count == 0) return;
            _audio.Player.Seek(ms / 1000.0);
            _lblTime.Text = FormatTime(ms, _timeline.TotalMs);
        };

        _log = new TextBox
        {
            Dock = DockStyle.Bottom,
            Height = 96,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(20, 21, 23),
            ForeColor = Color.FromArgb(150, 154, 160),
            BorderStyle = BorderStyle.None,
            Font = Theme.Mono(8.5f),
        };

        panel.Controls.Add(_strip);
        panel.Controls.Add(transport);
        panel.Controls.Add(_log);
        panel.Controls.Add(header);
        return panel;
    }

    private Panel BuildTransport()
    {
        var panel = new GlassPanel
        {
            Dock = DockStyle.Bottom,
            Height = 104,
            Tint = Theme.Panel,
            TintAlpha = 198,
            Padding = new Padding(16, 8, 16, 8),
        };

        _btnPlay = MakeButton("▶ 试听", 0, 6, 108, 36, primary: true);
        _btnPlay.Click += (_, _) => TogglePreview();

        _btnPreviewStop = MakeButton("■ 停止", 116, 6, 84, 36);
        _btnPreviewStop.Click += (_, _) => StopAll();

        _chkLoop = new CheckBox
        {
            Text = "循环",
            Location = new Point(212, 14),
            AutoSize = true,
            ForeColor = Theme.TextDim,
            FlatStyle = FlatStyle.Flat,
        };
        _chkLoop.CheckedChanged += (_, _) => _audio.Player.Loop = _chkLoop.Checked;

        var lblBpm = MakeCaption("BPM", 292, 12);
        _numBpm = new NumericUpDown
        {
            Location = new Point(332, 8),
            Width = 66,
            Minimum = 20,
            Maximum = 600,
            Value = 120,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };
        _numBpm.ValueChanged += (_, _) =>
        {
            if (_suppressUi) return;
            _score.Bpm = (double)_numBpm.Value;
            Rebuild(fullReload: false);
        };

        var lblGap = MakeCaption("音间隔 ms", 410, 12);
        _numGap = new NumericUpDown
        {
            Location = new Point(482, 8),
            Width = 60,
            Minimum = 5,
            Maximum = 400,
            Value = 30,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };
        _numGap.ValueChanged += (_, _) =>
        {
            if (_suppressUi) return;
            _score.GapMs = (int)_numGap.Value;
            Rebuild(fullReload: false);
        };

        var lblTr = MakeCaption("移调", 552, 12);
        _numTranspose = new NumericUpDown
        {
            Location = new Point(586, 8),
            Width = 56,
            Minimum = -24,
            Maximum = 24,
            Value = 0,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };
        _numTranspose.ValueChanged += (_, _) =>
        {
            if (_suppressUi) return;
            _transpose = (int)_numTranspose.Value;
            Rebuild(fullReload: false);
        };

        _lblTime = new Label
        {
            Text = "00:00.0 / 00:00.0",
            Location = new Point(0, 56),
            AutoSize = true,
            Font = Theme.Mono(9),
            ForeColor = Theme.TextDim,
        };

        var hint = new Label
        {
            Text = "空格 暂停/继续 · Esc 停止 · 点谱面跳转 · Ctrl+滚轮缩放 · 字母 = 游戏键",
            Location = new Point(150, 57),
            AutoSize = true,
            Font = Theme.Font(8),
            ForeColor = Theme.TextDim,
        };

        panel.Controls.AddRange([_btnPlay, _btnPreviewStop, _chkLoop, lblBpm, _numBpm, lblGap, _numGap, lblTr, _numTranspose, _lblTime, hint]);
        _transport = panel;
        return panel;
    }

    private Panel BuildRightPanel()
    {
        var panel = new GlassPanel
        {
            Dock = DockStyle.Right,
            Width = 344,
            Tint = Theme.Panel,
            TintAlpha = 180,
            Padding = new Padding(14, 8, 14, 10),
        };
        _panelRight = panel;

        var body = new TransparentPanel { Dock = DockStyle.Fill, AutoScroll = true };

        // ── 演奏 ──
        body.Controls.Add(SectionLabel("游戏内演奏", 0, 4));

        _btnGame = MakeButton("开始演奏", 0, 26, 150, 36, primary: true);
        _btnGame.Click += (_, _) => StartGame();
        _btnGameStop = MakeButton("停止", 162, 26, 148, 36, danger: true);
        _btnGameStop.Enabled = false;
        _btnGameStop.Click += (_, _) => StopGame();

        body.Controls.Add(_btnGame);
        body.Controls.Add(_btnGameStop);

        var lblCd = MakeCaption("倒计时", 0, 74);
        _numCountdown = new NumericUpDown
        {
            Location = new Point(52, 70),
            Width = 52,
            Minimum = 0,
            Maximum = 10,
            Value = 3,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Mono(9),
        };
        var lblSec = MakeCaption("秒", 108, 74);

        _chkDry = new CheckBox
        {
            Text = "仅测试（不发按键）",
            Location = new Point(146, 72),
            AutoSize = true,
            ForeColor = Theme.TextDim,
        };
        _chkDry.CheckedChanged += (_, _) => _game.DryRun = _chkDry.Checked;

        _chkHotkey = new CheckBox
        {
            Text = "启用全局热键",
            Location = new Point(0, 102),
            AutoSize = true,
            ForeColor = Theme.TextDim,
            Checked = true,
        };

        _btnHotkeyStart = MakeButton("", 0, 0, 92, 24);
        _btnHotkeyStart.Font = Theme.Font(8.5f);
        _btnHotkeyStart.Location = new Point(120, 98);
        _btnHotkeyStart.Click += (_, _) => ChangeHotkey(start: true);

        _btnHotkeyStop = MakeButton("", 0, 0, 92, 24);
        _btnHotkeyStop.Font = Theme.Font(8.5f);
        _btnHotkeyStop.Location = new Point(216, 98);
        _btnHotkeyStop.Click += (_, _) => ChangeHotkey(start: false);
        _chkHotkey.CheckedChanged += (_, _) =>
        {
            if (_chkHotkey.Checked) RegisterHotkeys();
            else UnregisterHotkeys();
        };

        var tip = new Label
        {
            Text = "演奏前：游戏里取出口琴，点开始后有倒计时。\n游戏建议无边框窗口；如游戏以管理员运行，本程序也要管理员。",
            Location = new Point(0, 126),
            Size = new Size(310, 40),
            Font = Theme.Font(8),
            ForeColor = Theme.TextDim,
        };

        body.Controls.AddRange([lblCd, _numCountdown, lblSec, _chkDry, _chkHotkey,
            _btnHotkeyStart, _btnHotkeyStop, tip]);

        // ── 音色（合成参数）──
        body.Controls.Add(SectionLabel("音色（实时合成，非录音）", 0, 172));
        _trkVolume = AddSlider(body, "音量", 196, 0);
        _trkBright = AddSlider(body, "明亮", 226, 1);
        _trkBreath = AddSlider(body, "气声", 256, 2);
        _trkVibrato = AddSlider(body, "颤音", 286, 3);

        // ── 键位表 ──
        body.Controls.Add(SectionLabel("键位对照（点格子试听）", 0, 318));
        _keymap = new KeyMapPanel
        {
            Location = new Point(0, 342),
            Size = new Size(312, 132),
        };
        _keymap.NoteClicked += (_, pitch) =>
        {
            // 只发一个独立单音，不去碰主谱的播放/暂停状态
            _audio.Player.Audition(pitch, 0.7);
            _keymap.SetActive(HarmonicaMap.FingeringsFor(pitch).FirstOrDefault());
            AppendLog($"试听单音 {HarmonicaMap.NoteName(pitch)}（{HarmonicaMap.JianpuName(pitch)}）");
        };
        body.Controls.Add(_keymap);

        // ── 外观 ──
        body.Controls.Add(SectionLabel("外观（背景）", 0, 486));
        var btnBackground = MakeButton("背景设置…", 0, 510, 150, 30);
        btnBackground.Click += (_, _) => OpenBackgroundSettings();
        var btnBackgroundDefault = MakeButton("恢复默认", 158, 510, 154, 30);
        btnBackgroundDefault.Click += (_, _) => ResetBackground();
        body.Controls.AddRange([btnBackground, btnBackgroundDefault]);

        panel.Controls.Add(body);
        return panel;
    }

    private static Label SectionLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        Font = Theme.Font(9.5f, FontStyle.Bold),
        ForeColor = Theme.Accent,
    };

    private static Label MakeCaption(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = Theme.TextDim,
        Font = Theme.Font(8.5f),
    };

    /// <summary>
    /// 添加一行滑块。行高固定 30px，与行距相等，相邻行不会互相覆盖。
    /// 初值必须在挂事件之前设置，否则构造期就会触发一次 ApplySynthSettings。
    /// </summary>
    private SliderRow AddSlider(Panel parent, string name, int y, int index)
    {
        var row = new SliderRow
        {
            Caption = name,
            Location = new Point(0, y),
            Size = new Size(312, 30),
            Value = index switch { 0 => 15, 1 => 55, 2 => 45, _ => 35 },
        };
        row.ValueChanged += (_, _) => ApplySynthSettings();
        parent.Controls.Add(row);
        return row;
    }

    private static Button MakeButton(string text, int x, int y, int w, int h, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Font(9.5f, FontStyle.Bold),
            BackColor = primary ? Theme.Accent : danger ? Color.FromArgb(58, 30, 32) : Theme.PanelAlt,
            ForeColor = primary ? Color.FromArgb(12, 16, 12) : danger ? Theme.Danger : Theme.Text,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(214, 250, 118) : Color.FromArgb(44, 46, 50);
        button.FlatAppearance.MouseDownBackColor = primary ? Theme.AccentDark : Theme.Border;
        return button;
    }

    private void OpenBackgroundSettings()
    {
        using var dialog = new BackgroundSettingsDialog(_background, _appearance.Clone());
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _appearance = dialog.Settings;
        _appearance.Save();
        ApplyBackgroundSettings();
    }

    private void ResetBackground()
    {
        _appearance = new BackgroundSettings();
        _appearance.Save();
        ApplyBackgroundSettings();
    }

    private void ApplyBackgroundSettings()
    {
        _background = BackgroundArt.TryLoad(_appearance.ResolveImagePath(), _appearance);
        Backdrop.SetArt(_background, this);
        ApplyPaletteToPanels();
        Invalidate(true);
        AppendLog(_background is null
            ? "背景：未找到可用图片，保持纯色"
            : $"背景：主色 {ColorTranslator.ToHtml(Backdrop.Palette.Dominant)}，缩放 {_appearance.Zoom:P0}，暗度 {_appearance.Dim}%");
    }

    /// <summary>把背景主色混进玻璃面板，换图后整窗色调跟着变，但文字和功能色不动。</summary>
    private void ApplyPaletteToPanels()
    {
        var tint = Backdrop.Palette.PanelTint;
        foreach (var control in Descendants(this))
        {
            if (control is GlassPanel panel && panel.TintAlpha > 0) panel.Tint = tint;
        }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        var stack = new Stack<Control>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (Control child in current.Controls)
            {
                yield return child;
                stack.Push(child);
            }
        }
    }

    /// <summary>
    /// 画一行的内容。背景与选中底色由 <see cref="LibraryListView"/> 统一画，
    /// 这里只负责文字和星标，避免每行重复铺背景。
    /// </summary>
    private void PaintSongRow(Graphics g, Rectangle bounds, int index, bool selected)
    {
        if (index < 0 || index >= _items.Count) return;

        var item = _items[index];

        // 字体与画刷每帧都要用，滚动时列表会重画十几行，改成共享实例，避免反复创建 GDI 对象
        var titleFont = Theme.UiFont(9.5f, selected ? FontStyle.Bold : FontStyle.Regular);
        var bodyFont = Theme.UiFont(8f);
        var titleColor = selected ? Theme.Text : Color.FromArgb(208, 210, 214);
        var bodyColor = Theme.TextDim;

        // 右侧留出星标的位置，标题不压上去
        // GDI 的 TextRenderer 比 GDI+ 的 DrawString 快，滚动时一帧要画十几行文字，差得很明显
        var textWidth = bounds.Width - 20 - FavStarWidth;
        var titleRect = new Rectangle(bounds.X + 12, bounds.Y + 4, textWidth, 20);
        TextRenderer.DrawText(g, item.Title, titleFont, titleRect, titleColor, _textFlags);

        var subRect = new Rectangle(bounds.X + 12, bounds.Y + 23, textWidth, 16);
        TextRenderer.DrawText(g, item.Subtitle, bodyFont, subRect, bodyColor, _textFlags);

        // 星标：实心金色=已收藏，空心灰色=未收藏。音阶自检这类虚拟项不参与收藏
        if (item.Kind is LibKind.Text or LibKind.Midi)
        {
            var fav = _favorites.Contains(item.Title);
            // 行高 42，星标占满整行高度并居中；14pt 的星形约 20px，肉眼一眼能分辨实心与空心
            var starRect = new Rectangle(bounds.Right - FavStarWidth - 2, bounds.Y + 2,
                FavStarWidth, bounds.Height - 4);
            TextRenderer.DrawText(g, fav ? "★" : "☆", Theme.UiFont(14f), starRect,
                fav ? Theme.Warn : Color.FromArgb(100, 104, 110), _starFlags);
        }
    }

    /// <summary>点某一行的星标：只切换收藏，不切换当前曲目。</summary>
    private void ToggleFavorite(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        var item = _items[index];
        if (item.Kind is not (LibKind.Text or LibKind.Midi)) return;

        _favorites.Toggle(item.Title);
        UpdateFavButton();
        _songList.Invalidate(_songList.GetItemRectangle(index));
        if (_favOnly && !_favorites.Contains(item.Title))
        {
            // 取消收藏后立刻从"仅收藏"列表里消失
            ApplyFilter();
        }
    }

    /// <summary>
    /// 把列表当前的行数、可见行数、首行同步给自绘滚动条。
    /// 列表自己滚动（滚轮、方向键、选中项变化）时窗体会再次调用，
    /// 所以两边不需要各存一份位置，滚动条只是显示器。
    /// </summary>
    /// <summary>把滚动条当前位置写到列表上，并同步滚动条自身（列表可能夹取过）。</summary>
    private void ApplyPendingScroll()
    {
        _songList.ScrollToRow(_listScroll.TopIndex);
        SyncListScroll();
    }

    private void SyncListScroll()
    {
        if (_listScroll is null || !_songList.IsHandleCreated) return;
        var visible = _songList.ClientSize.Height / Math.Max(1, _songList.ItemHeight);
        _listScroll.SetRange(_songList.RowCount, Math.Max(1, visible), _songList.TopIndex);
    }

    private void SetFavoritesOnly(bool on)
    {
        if (_favOnly == on) return;
        _favOnly = on;
        UpdateFavButton();
        ApplyFilter();
    }

    private void UpdateFavButton()
    {
        // 「全部」不带数量，避免 52px 宽度里塞进四位数被截断；「收藏」只显示数字。
        _chipAll.Text = "全部";
        _chipFav.Text = $"★ {_favorites.Count}";
        StyleChip(_chipAll, !_favOnly);
        StyleChip(_chipFav, _favOnly);
    }

    /// <summary>
    /// 平铺按钮的背景色可以在运行时改，但 FlatAppearance 里的悬停与按下色不会跟着变，
    /// 所以必须一并设置，否则选中态（亮底深字）悬停时会跳成深灰底 + 深字，字几乎看不见。
    /// </summary>
    private static void StyleChip(Button chip, bool selected)
    {
        chip.BackColor = selected ? Theme.Accent : Theme.PanelAlt;
        chip.ForeColor = selected ? Color.FromArgb(12, 16, 12) : Theme.Text;
        // 选中时边框与底色同色，视觉上不要一圈描边；未选中时用面板边框色勾出可点区域
        chip.FlatAppearance.BorderColor = selected ? Theme.Accent : Theme.Border;
        chip.FlatAppearance.MouseOverBackColor = selected
            ? Color.FromArgb(214, 250, 118)
            : Color.FromArgb(52, 54, 58);
        chip.FlatAppearance.MouseDownBackColor = selected ? Theme.AccentDark : Theme.Border;
    }

    // ────────────────────────────── 曲库 ──────────────────────────────

    private enum LibKind { Text, Midi, Scale, Empty }

    private sealed class LibItem
    {
        public LibKind Kind;
        public string Title = "";
        public string Path = "";
        public string Subtitle => Kind switch
        {
            LibKind.Midi => "MIDI 文件",
            LibKind.Scale => "内置 · 全音域 48–85 半音阶",
            LibKind.Empty => "换个关键字，或清空搜索框",
            _ => "文本曲谱",
        };
        public override string ToString() => Title;
    }

    private static string ResolveScoresRoot()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            System.IO.Path.Combine(baseDir, "scores"),
            System.IO.Path.Combine(baseDir, "..", "..", "..", "..", "scores"),
            System.IO.Path.Combine(baseDir, "..", "..", "..", "..", "..", "scores"),
        };
        foreach (var candidate in candidates)
        {
            var full = System.IO.Path.GetFullPath(candidate);
            if (Directory.Exists(full)) return full;
        }
        var created = System.IO.Path.Combine(baseDir, "scores");
        Directory.CreateDirectory(created);
        return created;
    }

    private void ReloadLibrary()
    {
        var keepPath = _songList.SelectedIndex >= 0 && _songList.SelectedIndex < _items.Count
            ? _items[_songList.SelectedIndex].Path
            : null;

        _allItems.Clear();
        _allItems.Add(new LibItem { Kind = LibKind.Scale, Title = "音阶自检 · C3–C#6 全半音" });

        if (Directory.Exists(_scoresRoot))
        {
            var texts = Directory.GetFiles(_scoresRoot, "*.txt")
                .OrderBy(System.IO.Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            // 内置示例曲固定排在前面，方便首次使用直接试听
            var builtIn = texts.FirstOrDefault(x =>
                string.Equals(System.IO.Path.GetFileNameWithoutExtension(x), "嘉豪小曲", StringComparison.Ordinal));
            if (builtIn is not null)
            {
                texts.Remove(builtIn);
                texts.Insert(0, builtIn);
            }

            foreach (var file in texts)
            {
                _allItems.Add(new LibItem
                {
                    Kind = LibKind.Text,
                    Title = System.IO.Path.GetFileNameWithoutExtension(file),
                    Path = file,
                });
            }
            foreach (var ext in new[] { "*.mid", "*.midi" })
            {
                foreach (var file in Directory.GetFiles(_scoresRoot, ext)
                             .OrderBy(System.IO.Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase))
                {
                    _allItems.Add(new LibItem
                    {
                        Kind = LibKind.Midi,
                        Title = System.IO.Path.GetFileNameWithoutExtension(file),
                        Path = file,
                    });
                }
            }
        }

        // 曲目被删除或改名后，收藏里会留下不存在的名字，刷新时清掉
        _favorites.Prune(_allItems
            .Where(x => x.Kind is LibKind.Text or LibKind.Midi)
            .Select(x => x.Title));
        UpdateFavButton();

        ApplyFilter(keepPath);
    }

    /// <summary>按搜索框内容过滤曲库。keepPath 用于尽量保持当前选中项。</summary>
    private void ApplyFilter(string? keepPath = null)
    {
        var key = (_search?.Text ?? string.Empty).Trim();
        if (keepPath is null && _songList.SelectedIndex >= 0 && _songList.SelectedIndex < _items.Count)
        {
            keepPath = _items[_songList.SelectedIndex].Path;
        }

        _items.Clear();
        foreach (var item in _allItems)
        {
            if (_favOnly && !_favorites.Contains(item.Title)) continue;
            if (key.Length == 0 ||
                item.Title.Contains(key, StringComparison.CurrentCultureIgnoreCase) ||
                item.Path.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                _items.Add(item);
            }
        }

        _suppressUi = true;
        _songList.RowCount = _items.Count;
        _songList.Reload();
        _suppressUi = false;
        SyncListScroll();

        if (_items.Count == 0)
        {
            // 空结果放一条占位，否则用户会以为列表坏了
            var hint = _favOnly
                ? (key.Length > 0 ? $"收藏里没有匹配「{key}」的曲目" : "还没有收藏的曲目，点曲名右侧的星标添加")
                : $"没有匹配「{key}」的曲目";
            _items.Add(new LibItem
            {
                Kind = LibKind.Empty,
                Title = hint,
            });
            _suppressUi = true;
            _songList.RowCount = _items.Count;
            _songList.Reload();
            _suppressUi = false;
            SyncListScroll();
            _songList.SelectedIndex = 0;
            return;
        }
        var index = string.IsNullOrEmpty(keepPath) ? -1 : _items.FindIndex(x => x.Path == keepPath);
        if (index >= 0)
        {
            _songList.SelectedIndex = index;
            return;
        }
        // 有搜索词时选第一条结果；无搜索词时优先内置示例曲
        var fallback = key.Length > 0
            ? 0
            : _items.FindIndex(x => x.Title.StartsWith("嘉豪小曲", StringComparison.Ordinal));
        _songList.SelectedIndex = fallback >= 0 ? fallback : 0;
    }

    private void LoadItem(LibItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case LibKind.Empty:
                    return;
                case LibKind.Scale:
                    ApplyScore(ScoreFactory.ScaleTest(), []);
                    break;
                case LibKind.Text:
                    LoadTextScore(item.Path);
                    break;
                case LibKind.Midi:
                    ImportMidiFile(item.Path);
                    break;
            }
        }
        catch (Exception ex)
        {
            AppendLog("载入失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "载入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadTextScore(string path)
    {
        var text = File.ReadAllText(path);
        var result = ScoreParser.Parse(text, System.IO.Path.GetFileNameWithoutExtension(path));
        result.Score.SourcePath = path;
        ApplyScore(result.Score, result.Warnings);
    }

    private void ImportScoreText()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "曲谱文本 (*.txt)|*.txt|所有文件 (*.*)|*.*",
            Title = "导入曲谱文本",
            InitialDirectory = _scoresRoot,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        LoadTextScore(dialog.FileName);
        AppendLog($"已导入 {System.IO.Path.GetFileName(dialog.FileName)}");
    }

    private void ImportMidi()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "MIDI (*.mid;*.midi)|*.mid;*.midi|所有文件 (*.*)|*.*",
            Title = "导入 MIDI",
            InitialDirectory = _scoresRoot,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ImportMidiFile(dialog.FileName);
    }

    private void ImportMidiFile(string path)
    {
        var song = MidiSong.Load(path);
        if (song.Tracks.Count == 0)
        {
            MessageBox.Show(this, "这个 MIDI 里没有音轨。", "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var picker = new MidiTrackDialog(song, System.IO.Path.GetFileNameWithoutExtension(path));
        if (picker.ShowDialog(this) != DialogResult.OK) return;

        var imported = MidiImporter.Import(song, picker.SelectedTrack, picker.Bpm, _score.GapMs, picker.Transpose);
        imported.Score.SourcePath = path;
        ApplyScore(imported.Score, imported.Warnings);
        AppendLog($"已导入 MIDI：{System.IO.Path.GetFileName(path)} · 音轨 {picker.SelectedTrack}");
    }

    private void OpenScoresFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _scoresRoot,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppendLog("打开目录失败：" + ex.Message);
        }
    }

    // ────────────────────────────── 曲谱管线 ──────────────────────────────

    private void ApplyScore(Score score, IEnumerable<string> warnings)
    {
        StopPreview();
        StopGame();

        _score = score;
        _transpose = 0;

        _suppressUi = true;
        _numBpm.Value = (decimal)Math.Clamp(score.Bpm, 20, 600);
        _numGap.Value = Math.Clamp(score.GapMs, 5, 400);
        _numTranspose.Value = 0;
        _suppressUi = false;

        Rebuild(fullReload: true);

        foreach (var warning in warnings) AppendLog("提示：" + warning);
    }

    private void Rebuild(bool fullReload)
    {
        _fingering = FingeringOptimizer.Assign(_score.Notes, _transpose);
        _timeline = Timeline.Build(_score, _fingering);

        _strip.SetScore(_timeline.Notes, _score.BeatMs, _timeline.TotalMs);
        _audio.Player.Load(_timeline.Notes, 0);
        _previewing = false;
        _paused = false;
        _btnPlay.Text = "▶ 试听";

        _lblTitle.Text = _score.Title;
        var dur = _timeline.TotalMs / 1000.0;
        _lblMeta.Text =
            $"{_score.Bpm:0.##} BPM · {_timeline.Notes.Count} 音 · 时长 {TimeSpan.FromSeconds(dur):m\\:ss\\.f} · " +
            $"音间隔 {_score.GapMs}ms · 修饰键切换 {_fingering.ModifierChanges} 次" +
            (_transpose != 0 ? $" · 移调 {_transpose:+0;-0}" : "") +
            (_score.Notes.Count != _timeline.Notes.Count ? $" · {_score.Notes.Count - _timeline.Notes.Count} 音超出音域被舍弃" : "");

        var warn = _timeline.Warnings.Concat(_fingering.Unplayable.Count > 0
            ? [$"{_fingering.Unplayable.Count} 个音无法在口琴上发出（C3–C#6 之外）"]
            : []).ToList();
        _lblWarn.Text = warn.Count == 0 ? "" : "⚠ " + string.Join("；", warn.Take(2));
        _lblTime.Text = FormatTime(0, _timeline.TotalMs);
        _keymap.SetActive(_timeline.Notes.Count > 0 ? _timeline.Notes[0].Fingering : null);

        UpdateStateLabel();
    }

    private static string FormatTime(double ms, double totalMs)
    {
        string F(double v)
        {
            var t = TimeSpan.FromMilliseconds(Math.Max(0, v));
            return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 100}";
        }
        return $"{F(ms)} / {F(totalMs)}";
    }

    private void UpdateStateLabel()
    {
        var elevated = InputSender.IsElevated();
        var mode = _game.IsRunning ? "演奏中" : _previewing ? (_paused ? "试听暂停" : "试听中") : "待命";
        _lblState.Text = $"{mode}   ·   {(elevated ? "管理员" : "普通权限")}   ·   " +
                         $"{HotkeySettings.NameOf(_hotkeys.StartVk)} 开始 / {HotkeySettings.NameOf(_hotkeys.StopVk)} 停止";
        _lblState.ForeColor = _game.IsRunning ? Theme.Accent : Theme.TextDim;
    }

    // ────────────────────────────── 试听 ──────────────────────────────

    private void TogglePreview()
    {
        if (_timeline.Notes.Count == 0)
        {
            MessageBox.Show(this, "当前曲谱没有可演奏的音。", "无法试听", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // 没有可用音频设备时，播放器不会有人来拉数据，状态会永远停在"播放中"。
        // 这里直接拦住，避免界面卡在一个假装在放的状态里。
        if (!_audio.Available)
        {
            AppendLog("没有可用音频设备，试听无法出声；演奏功能不受影响");
            MessageBox.Show(this,
                "没有找到可用的音频输出设备（声卡被独占或未启用）。\n演奏功能不受影响，可以先测演奏。",
                "无法试听", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_game.IsRunning) StopGame();

        if (_previewing)
        {
            if (_paused)
            {
                _audio.Player.Play();
                _paused = false;
                _btnPlay.Text = "⏸ 暂停";
            }
            else
            {
                _audio.Player.PausePlayback();
                _paused = true;
                _btnPlay.Text = "▶ 继续";
            }
            UpdateStateLabel();
            return;
        }

        _audio.Player.Loop = _chkLoop.Checked;
        _audio.Player.Load(_timeline.Notes, 0);
        _audio.Player.Play();
        _previewing = true;
        _paused = false;
        _btnPlay.Text = "⏸ 暂停";
        UpdateStateLabel();
    }

    private void StopPreview()
    {
        if (!_previewing) return;
        _audio.Player.Stop();
        _previewing = false;
        _paused = false;
        _btnPlay.Text = "▶ 试听";
        _lblTime.Text = FormatTime(0, _timeline.TotalMs);
        UpdateStateLabel();
    }

    private void OnPreviewFinished()
    {
        _previewing = false;
        _paused = false;
        _btnPlay.Text = "▶ 试听";
        _lblTime.Text = FormatTime(_timeline.TotalMs, _timeline.TotalMs);
        UpdateStateLabel();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_timeline.Notes.Count == 0) return;

        var ms = _audio.Player.PositionSec * 1000;
        _strip.SetPosition(ms);
        _lblTime.Text = FormatTime(ms, _timeline.TotalMs);

        if (_previewing && !_paused)
        {
            var index = Timeline.IndexAt(_timeline.Notes, ms);
            if (index >= 0 && index < _timeline.Notes.Count)
            {
                _keymap.SetActive(_timeline.Notes[index].Fingering);
            }
        }
    }

    private void ApplySynthSettings()
    {
        _audio.Player.Settings.Volume = _trkVolume.Value / 100.0;
        _audio.Player.Settings.Brightness = _trkBright.Value / 100.0;
        _audio.Player.Settings.Breath = _trkBreath.Value / 100.0;
        _audio.Player.Settings.Vibrato = _trkVibrato.Value / 100.0;
    }

    // ────────────────────────────── 演奏 ──────────────────────────────

    private void StartGame()
    {
        if (_game.IsRunning) return;
        if (_timeline.Notes.Count == 0)
        {
            AppendLog("没有可演奏的音，先载入曲谱");
            return;
        }
        if (_previewing) StopPreview();

        _game.DryRun = _chkDry.Checked;
        _btnGame.Enabled = false;
        _btnGameStop.Enabled = true;
        _game.Start(_timeline.Notes, (double)_numCountdown.Value);
        UpdateStateLabel();
    }

    private void StopGame()
    {
        // GamePlayer.Stop() 现在只在真演奏/真有键按着时才动系统输入，空闲调用不产生任何注入
        _game.Stop();
        _btnGame.Enabled = true;
        _btnGameStop.Enabled = false;
        UpdateStateLabel();
    }

    /// <summary>试听和演奏共用一个「停止」：用户看到「■ 停止」时不该还要判断停的是哪一个。</summary>
    private void StopAll()
    {
        StopPreview();
        StopGame();
    }

    /// <summary>热键文案：按钮和状态栏都跟着当前绑定走，界面不会写着 F6 实际绑的是 F7。</summary>
    private void UpdateHotkeyUi()
    {
        var start = HotkeySettings.NameOf(_hotkeys.StartVk);
        var stop = HotkeySettings.NameOf(_hotkeys.StopVk);
        _btnGame.Text = $"开始演奏  {start}";
        _btnGameStop.Text = $"停止  {stop}";
        _btnHotkeyStart.Text = $"开始键 {start}";
        _btnHotkeyStop.Text = $"停止键 {stop}";
        UpdateStateLabel();
    }

    /// <summary>改一个热键：先解除注册（捕获期间按键不能触发演奏），选完再按新键重新注册。</summary>
    private void ChangeHotkey(bool start)
    {
        var action = start ? "开始演奏" : "停止";
        var current = start ? _hotkeys.StartVk : _hotkeys.StopVk;
        var other = start ? _hotkeys.StopVk : _hotkeys.StartVk;

        UnregisterHotkeys();
        var picked = 0;
        try
        {
            using var dialog = new HotkeyCaptureDialog(action, current, other);
            if (dialog.ShowDialog(this) == DialogResult.OK) picked = dialog.ResultVk;
        }
        finally
        {
            if (picked == 0) RegisterHotkeys();
        }

        if (picked == 0) return;

        if (start) _hotkeys.StartVk = picked; else _hotkeys.StopVk = picked;
        _hotkeys.Normalize();
        UpdateHotkeyUi();
        _hotkeys.Save();

        if (_chkHotkey.Checked && !RegisterHotkeys())
        {
            // 新键被别的程序占着：恢复原绑定，界面和日志都不能停在"看着改了其实没生效"的状态
            if (start) _hotkeys.StartVk = current; else _hotkeys.StopVk = current;
            _hotkeys.Normalize();
            UpdateHotkeyUi();
            _hotkeys.Save();
            RegisterHotkeys();
            AppendLog($"热键 {HotkeySettings.NameOf(picked)} 注册失败（可能被其他程序占用），已恢复为 " +
                      HotkeySettings.NameOf(start ? _hotkeys.StartVk : _hotkeys.StopVk));
            return;
        }

        AppendLog($"「{action}」热键改为 {HotkeySettings.NameOf(start ? _hotkeys.StartVk : _hotkeys.StopVk)}");
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>自绘滚动条当前的首行位置，供自测比对。</summary>
    public int ScrollBarTop => _listScroll.TopIndex;

    /// <summary>
    /// 开发期自测：向列表窗口发真实 WM_MOUSEWHEEL，确认滚轮滚动生效、滚动条跟随、边界正确。
    /// 用真实消息而不是直接改 TopIndex —— 后者绕过了消息处理，测不出“滚轮没反应”这类问题。
    /// </summary>
    public IReadOnlyList<string> RunWheelSelfTest()
    {
        const int WM_MOUSEWHEEL = 0x020A;
        var lines = new List<string>();

        void Wheel(int delta)
        {
            var wParam = (IntPtr)((delta & 0xFFFF) << 16);
            SendMessage(_songList.Handle, WM_MOUSEWHEEL, wParam, IntPtr.Zero);
        }

        bool near(int a, int b) => Math.Abs(a - b) <= 1;

        if (_songList.RowCount <= _songList.VisibleRowCount)
        {
            lines.Add($"SKIP 条目 {_songList.RowCount} 不足一屏 {_songList.VisibleRowCount}");
            return lines;
        }

        _songList.ScrollToRow(0);
        SyncListScroll();
        var start = _songList.TopIndex;
        lines.Add($"可见行 {_songList.VisibleRowCount} / 共 {_songList.RowCount} 条，起始 TopIndex={start}");

        Wheel(-120);
        var down = _songList.TopIndex;
        lines.Add($"{(down > start ? "PASS" : "FAIL")} 滚轮向下：{start} → {down}");
        lines.Add($"{(near(ScrollBarTop, down) ? "PASS" : "FAIL")} 滚动条跟随：bar={ScrollBarTop} list={down}");

        Wheel(120);
        var back = _songList.TopIndex;
        lines.Add($"{(back < down ? "PASS" : "FAIL")} 滚轮向上：{down} → {back}");
        lines.Add($"{(near(ScrollBarTop, back) ? "PASS" : "FAIL")} 滚动条跟随：bar={ScrollBarTop} list={back}");

        for (var i = 0; i < 200; i++) Wheel(-120);
        var bottom = _songList.TopIndex;
        var max = _songList.MaxTopIndex;
        lines.Add($"{(bottom == max ? "PASS" : "FAIL")} 滚到底停在末页：{bottom} / 上限 {max}");
        lines.Add($"{(near(ScrollBarTop, max) ? "PASS" : "FAIL")} 滚动条同步到底：bar={ScrollBarTop}");

        for (var i = 0; i < 200; i++) Wheel(120);
        lines.Add($"{(_songList.TopIndex == 0 ? "PASS" : "FAIL")} 滚到顶回到 0：{_songList.TopIndex}");

        // 拖动/点击滚动条走另一个入口，这里确认它也能驱动列表
        _listScroll.SetRange(_songList.RowCount, _songList.VisibleRowCount, 9999);
        var clamped = _listScroll.TopIndex;
        lines.Add($"{(clamped == max ? "PASS" : "FAIL")} 滚动条越界被夹到末页：{clamped} / {max}");

        // 键盘：去掉 WS_VSCROLL 后要确认方向键与翻页键仍然生效
        _songList.Focus();
        _songList.SelectedIndex = 0;
        _songList.ScrollToRow(0);
        SyncListScroll();
        for (var i = 0; i < 20; i++)
        {
            SendMessage(_songList.Handle, 0x0100 /* WM_KEYDOWN */, (IntPtr)0x28 /* VK_DOWN */, IntPtr.Zero);
            SendMessage(_songList.Handle, 0x0101 /* WM_KEYUP */, (IntPtr)0x28, IntPtr.Zero);
        }
        lines.Add($"{(_songList.SelectedIndex >= 20 ? "PASS" : "FAIL")} 方向键移动选中项：{_songList.SelectedIndex}");
        lines.Add($"{(_songList.TopIndex > 0 ? "PASS" : "FAIL")} 越过一屏后列表跟着滚：TopIndex={_songList.TopIndex}");
        lines.Add($"{(near(ScrollBarTop, _songList.TopIndex) ? "PASS" : "FAIL")} 滚动条跟随键盘：bar={ScrollBarTop}");

        var beforePage = _songList.TopIndex;
        SendMessage(_songList.Handle, 0x0100, (IntPtr)0x22 /* VK_NEXT */, IntPtr.Zero);
        SendMessage(_songList.Handle, 0x0101, (IntPtr)0x22, IntPtr.Zero);
        lines.Add($"{(_songList.TopIndex > beforePage ? "PASS" : "FAIL")} PgDn 翻页：{beforePage} → {_songList.TopIndex}");

        var beforeHome = _songList.TopIndex;
        SendMessage(_songList.Handle, 0x0100, (IntPtr)0x24 /* VK_HOME */, IntPtr.Zero);
        SendMessage(_songList.Handle, 0x0101, (IntPtr)0x24, IntPtr.Zero);
        lines.Add($"{(_songList.TopIndex < beforeHome || beforeHome == 0 ? "PASS" : "FAIL")} Home 回到首行：{beforeHome} → {_songList.TopIndex}");
        return lines;
    }

    /// <summary>
    /// 开发期自测：点按钮走一遍所有停止入口，确认停止不只靠热键。
    /// 全程 DryRun（仅测试），不向系统注入任何键鼠。
    /// </summary>
    public IReadOnlyList<string> RunGameSelfTest()
    {
        var lines = new List<string>();
        void Check(bool ok, string what, string actual = "") =>
            lines.Add((ok ? "PASS " : "FAIL ") + what + (actual.Length > 0 ? "：" + actual : ""));

        void Pump(int ms)
        {
            var until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        _chkDry.Checked = true;          // 仅测试：不注入键鼠
        _numCountdown.Value = 0;
        StopAll();
        Pump(80);

        // 1. 开始演奏按钮
        _btnGame.PerformClick();
        Pump(200);
        Check(_game.IsRunning, "点「开始演奏」进入演奏状态", $"running={_game.IsRunning}");
        Check(!_btnGame.Enabled && _btnGameStop.Enabled, "演奏中：开始禁用、停止可用",
            $"{_btnGame.Enabled}/{_btnGameStop.Enabled}");

        // 2. 右侧面板的停止按钮
        _btnGameStop.PerformClick();
        Pump(300);
        Check(!_game.IsRunning, "点「停止」按钮能停下", $"running={_game.IsRunning}");
        Check(_btnGame.Enabled && !_btnGameStop.Enabled, "停止后按钮恢复",
            $"{_btnGame.Enabled}/{_btnGameStop.Enabled}");

        // 3. 停止后立刻再点开始（Stop 必须同步收尾，否则这里会"点了没反应"）
        _btnGame.PerformClick();
        Pump(200);
        Check(_game.IsRunning, "停止后立刻再点开始能重新开始", $"running={_game.IsRunning}");
        if (_game.IsRunning) { StopGame(); Pump(120); }

        // 4. 演奏中点播放控制栏的「■ 停止」（用户最容易点到的那个）
        _btnGame.PerformClick();
        Pump(200);
        _btnPreviewStop.PerformClick();
        Pump(400);
        Check(!_game.IsRunning, "演奏中点播放栏「■ 停止」也能停下", $"running={_game.IsRunning}");
        if (_game.IsRunning) { StopGame(); Pump(120); }

        // 5. 演奏中按 Esc
        _btnGame.PerformClick();
        Pump(200);
        var keyMsg = new Message();
        ProcessCmdKey(ref keyMsg, Keys.Escape);
        Pump(400);
        Check(!_game.IsRunning, "演奏中按 Esc 能停下", $"running={_game.IsRunning}");
        if (_game.IsRunning) { StopGame(); Pump(120); }

        // 6. 改键后 WM_HOTKEY 仍能开始演奏（注册结果 + 消息路由，两者都要对）
        var previousStart = _hotkeys.StartVk;
        _hotkeys.StartVk = 0x76;   // F7
        var registered = RegisterHotkeys();
        Check(registered, "把开始键改成 F7 后注册成功", $"registered={registered}");
        SendMessage(Handle, WmHotkey, (IntPtr)HkStart, IntPtr.Zero);
        Pump(250);
        Check(_game.IsRunning, "新热键的 WM_HOTKEY 能开始演奏", $"running={_game.IsRunning}");
        if (_game.IsRunning) { StopGame(); Pump(120); }

        _hotkeys.StartVk = previousStart;
        RegisterHotkeys();
        UpdateHotkeyUi();

        return lines;
    }

    /// <summary>
    /// 开发期核对：各区域在客户区里的矩形。文档配图的标注坐标直接取自这里，
    /// 不再靠人眼看截图数像素——面板宽度一改，旧坐标就全错。
    /// </summary>
    public IReadOnlyDictionary<string, Rectangle> LayoutRegions()
    {
        Rectangle R(Control control) =>
            RectangleToClient(control.RectangleToScreen(control.ClientRectangle));

        return new Dictionary<string, Rectangle>
        {
            ["library"] = R(_panelLeft),
            ["header"] = R(_centerHeader),
            ["roll"] = R(_strip),
            ["transport"] = R(_transport),
            ["right"] = R(_panelRight),
            ["log"] = R(_log),
        };
    }

    /// <summary>开发期核对：设置曲库搜索词（走与用户输入相同的事件链）。</summary>
    public void SetSearchText(string text) => _search.Text = text;
    /// <summary>开发期核对：直接切到收藏视图，用于截图验证选中态样式。</summary>
    public void SetFavoritesFilter(bool on) => SetFavoritesOnly(on);

    /// <summary>开发期核对：把曲库首行设到指定索引，用于验证滚动后背景是否错位。</summary>
    public void SetLibraryTopIndex(int index) => _songList.TopIndex = index;

    /// <summary>开发期核对拖动：把自绘滚动条交给测试代码发真实鼠标消息。</summary>
    public DarkScrollBar ListScrollBar => _listScroll;

    /// <summary>开发期核对拖动：列表当前首行。</summary>
    public int LibraryTopIndex => _songList.TopIndex;

    /// <summary>开发期核对拖动：一屏能显示的行数。</summary>
    public int LibraryVisibleRows => _songList.VisibleRowCount;

    /// <summary>
    /// 开发期核对：抓取窗口在屏幕上的真实像素。
    /// 与 <see cref="CaptureTo"/> 的区别是走屏幕合成结果，能反映原生控件的实际遮挡与裁切。
    /// </summary>
    public void CaptureScreen(string path)
    {
        var rect = Bounds;
        using var bitmap = new Bitmap(rect.Width, rect.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(rect.Location, Point.Empty, rect.Size);
        }
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 开发期自测：向窗口发真实 WM_NCHITTEST，确认没有系统标题栏、顶栏能拖动、边缘能缩放、
    /// 三枚窗口按钮收客户端消息。命中测试靠消息，直接读字段测不出来。
    /// </summary>
    public IReadOnlyList<string> RunChromeSelfTest()
    {
        var lines = new List<string>();
        void Check(bool ok, string what, string actual = "") =>
            lines.Add((ok ? "PASS " : "FAIL ") + what + (actual.Length > 0 ? "：" + actual : ""));

        int Hit(Point client)
        {
            var screen = PointToScreen(client);
            var lParam = (IntPtr)((screen.Y << 16) | (screen.X & 0xFFFF));
            return (int)SendMessage(Handle, WindowChrome.WmNcHitTest, IntPtr.Zero, lParam);
        }

        Check(ClientSize.Width == Width && ClientSize.Height == Height,
            "客户区等于整窗（系统标题栏已裁掉）",
            $"{ClientSize.Width}×{ClientSize.Height} vs {Width}×{Height}");

        Check(Hit(new Point(400, 30)) == WindowChrome.HtCaption, "顶栏空白处返回标题栏（可拖动）");
        Check(Hit(new Point(120, 20)) == WindowChrome.HtCaption, "顶栏标题文字上也能拖动窗口");

        var minCenter = new Point(_rectMin.Left + _rectMin.Width / 2, _rectMin.Top + _rectMin.Height / 2);
        var maxCenter = new Point(_rectMax.Left + _rectMax.Width / 2, _rectMax.Top + _rectMax.Height / 2);
        var closeCenter = new Point(_rectClose.Left + _rectClose.Width / 2, _rectClose.Top + _rectClose.Height / 2);
        Check(Hit(minCenter) == WindowChrome.HtClient, "最小化按钮收客户端消息（可点击）");
        Check(Hit(maxCenter) == WindowChrome.HtClient, "最大化按钮收客户端消息（可点击）");
        Check(Hit(closeCenter) == WindowChrome.HtClient, "关闭按钮收客户端消息（可点击）");

        Check(Hit(new Point(2, ClientSize.Height / 2)) == WindowChrome.HtLeft, "左边缘可缩放");
        Check(Hit(new Point(ClientSize.Width - 3, ClientSize.Height / 2)) == WindowChrome.HtRight, "右边缘可缩放");
        Check(Hit(new Point(ClientSize.Width / 2, 2)) == WindowChrome.HtTop, "上边缘可缩放");
        Check(Hit(new Point(2, 2)) == WindowChrome.HtTopLeft, "左上角可缩放");
        Check(Hit(new Point(ClientSize.Width - 3, ClientSize.Height - 3)) == WindowChrome.HtBottomRight,
            "右下角可缩放");
        Check(Hit(new Point(ClientSize.Width / 2, ClientSize.Height / 2)) == WindowChrome.HtClient,
            "内容区按客户区处理");

        var origin = WindowState;
        var normalHeight = ClientSize.Height;
        WindowState = FormWindowState.Maximized;
        Application.DoEvents();
        var work = Screen.FromHandle(Handle).WorkingArea;
        // 最大化时窗口外框会比工作区大一圈（每边 8px），要看客户区的屏幕位置才算准
        var client = RectangleToScreen(ClientRectangle);
        Check(client.Left >= work.Left && client.Top >= work.Top &&
              client.Right <= work.Right && client.Bottom <= work.Bottom,
            "最大化后客户区不超出工作区", client.ToString());
        Check(Math.Abs(client.Width - work.Width) <= 1, "最大化后客户区宽度贴合工作区",
            $"{client.Width} vs {work.Width}");
        WindowState = origin;
        Application.DoEvents();
        Check(ClientSize.Height == normalHeight, "还原后客户区高度回到原值",
            $"{ClientSize.Height} vs {normalHeight}");

        // 真点一下最大化按钮：走的是窗体自己的鼠标消息处理，能测出「按钮画了但点不动」
        void ClickAt(Point point)
        {
            var lParam = (IntPtr)((point.Y << 16) | (point.X & 0xFFFF));
            SendMessage(Handle, 0x0201, (IntPtr)1, lParam);
            SendMessage(Handle, 0x0202, IntPtr.Zero, lParam);
        }

        var tap = new Point(_rectMax.Left + 6, _rectMax.Top + 6);
        ClickAt(tap);
        Application.DoEvents();
        Check(WindowState == FormWindowState.Maximized, "点最大化按钮真的最大化", WindowState.ToString());

        // 最大化后顶栏更宽，按钮位置已经重排，要按新矩形再点
        ClickAt(new Point(_rectMax.Left + 6, _rectMax.Top + 6));
        Application.DoEvents();
        Check(WindowState == FormWindowState.Normal, "再点一次还原", WindowState.ToString());

        return lines;
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

    /// <summary>
    /// 开发期核对：向 DWM 要窗口的合成结果（PrintWindow + PW_RENDERFULLCONTENT）。
    ///
    /// 和另外两种的区别：DrawToBitmap 会把非客户区叠进客户区（顶部多一层标题栏），
    /// CopyFromScreen 要求窗口真的在前台，这个环境里微信/浏览器经常抢焦点，抓到的就是别人。
    /// 这个方式不需要前台，也不会重复画标题栏，适合生成文档配图。
    /// </summary>
    public void CaptureDwm(string path)
    {
        using var bitmap = new Bitmap(Width, Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            var hdc = g.GetHdc();
            try
            {
                PrintWindow(Handle, hdc, 2 /* PW_RENDERFULLCONTENT */);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>开发期核对：把当前界面画成 PNG。</summary>
    public void CaptureTo(string path)
    {
        using var bitmap = new Bitmap(Width, Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Theme.Bg);
        }
        DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    // ────────────────────────────── 杂项 ──────────────────────────────

    /// <summary>按当前设置注册全局热键。返回是否两个都注册成功（供改键失败时回滚）。</summary>
    private bool RegisterHotkeys()
    {
        UnregisterHotkeys();
        if (!_chkHotkey.Checked) return false;

        var start = _hotkeys.StartVk;
        var stop = _hotkeys.StopVk;
        var okStart = RegisterHotKey(Handle, HkStart, 0, (uint)start);
        var okStop = RegisterHotKey(Handle, HkStop, 0, (uint)stop);
        if (!okStart)
            AppendLog($"{HotkeySettings.NameOf(start)} 全局热键注册失败（可能被其他程序占用），仍可用界面按钮");
        if (!okStop)
            AppendLog($"{HotkeySettings.NameOf(stop)} 全局热键注册失败（可能被其他程序占用），仍可用界面按钮");
        return okStart && okStop;
    }

    private void UnregisterHotkeys()
    {
        try
        {
            UnregisterHotKey(Handle, HkStart);
            UnregisterHotKey(Handle, HkStop);
        }
        catch
        {
            // 忽略
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Esc = 全部停止（试听 + 演奏）。演奏时最容易想到的就是按 Esc，不能只停试听。
        if (keyData == Keys.Escape && (_game.IsRunning || _previewing))
        {
            StopAll();
            return true;
        }

        // 空格只在试听中拦截，避免抢走输入框里的空格
        if (_previewing && keyData == Keys.Space)
        {
            TogglePreview();   // 暂停 / 继续
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void WndProc(ref Message m)
    {
        // 先让 WindowChrome 把非客户区裁掉，再去处理边缘缩放与标题栏拖动
        if (WindowChrome.HandleNcCalcSize(ref m, Handle)) return;

        if (m.Msg == WindowChrome.WmNcHitTest)
        {
            var code = ChromeHitTest(ScreenPointOf(m.LParam));
            if (code != 0)
            {
                m.Result = (IntPtr)code;
                return;
            }
        }

        if (m.Msg == WmHotkey)
        {
            var id = m.WParam.ToInt32();
            if (id == HkStart && _chkHotkey.Checked) StartGame();
            else if (id == HkStop && _chkHotkey.Checked) StopGame();
            return;
        }

        base.WndProc(ref m);
    }

    private void AppendLog(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(AppendLog), message);
            return;
        }
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _log.AppendText(line + Environment.NewLine);
        if (_log.Lines.Length > 400)
        {
            var lines = _log.Lines;
            _log.Lines = lines.Skip(lines.Length - 300).ToArray();
        }
    }
}
