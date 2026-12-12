using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace DeltaHarmonica.UI;

/// <summary>
/// 背景设置对话框：左侧是真实比例的预览，右侧是缩放、模糊、暗度与图片来源。
/// 预览里可以直接拖动图片定位，滚轮以鼠标为中心缩放。
/// </summary>
public sealed class BackgroundSettingsDialog : Form
{
    private readonly BackgroundSettings _settings;
    private readonly BackgroundPreview _preview = null!;
    private readonly Panel _swatch = null!;
    private readonly Label _swatchText = null!;
    private SliderRow _zoom = null!;
    private SliderRow _blur = null!;
    private SliderRow _dim = null!;
    private BackgroundArt? _previewArt;
    private bool _loading;

    public BackgroundSettings Settings => _settings;

    public BackgroundSettingsDialog(BackgroundArt? current, BackgroundSettings settings)
    {
        _settings = settings.Clone();
        _settings.Normalize();

        Text = "背景设置";
        Icon = AppIcon.Window;
        ClientSize = new Size(1000, 640);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Font(9);

        // 预览按主窗口 1260×800 的比例做，拖动位置才有参考价值
        var previewHost = new Panel
        {
            Location = new Point(16, 16),
            Size = new Size(640, 406),
            BackColor = Theme.Bg,
            Padding = new Padding(0),
        };

        _preview = new BackgroundPreview
        {
            Dock = DockStyle.Fill,
            Art = null,
        };
        _preview.SettingsChanged += (_, _) =>
        {
            if (_loading) return;
            _loading = true;
            _zoom.Value = (int)Math.Round(_settings.Zoom * 100);
            _loading = false;
        };
        previewHost.Controls.Add(_preview);

        var side = new Panel
        {
            Location = new Point(672, 16),
            Size = new Size(312, 552),
            BackColor = Theme.Panel,
            Padding = new Padding(12, 10, 12, 10),
        };

        var head = new Label
        {
            Text = "背景与位置",
            Location = new Point(0, 2),
            AutoSize = true,
            Font = Theme.Font(11, FontStyle.Bold),
            ForeColor = Theme.Accent,
        };

        var colorCaption = new Label
        {
            Text = "主色",
            Location = new Point(0, 34),
            AutoSize = true,
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8.5f),
        };
        _swatch = new Panel
        {
            Location = new Point(44, 33),
            Size = new Size(16, 16),
            BackColor = Theme.PanelAlt,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _swatchText = new Label
        {
            Text = "--",
            Location = new Point(68, 34),
            AutoSize = true,
            ForeColor = Theme.Text,
            Font = Theme.Mono(8.5f),
        };

        var btnPick = DialogButton("选择图片…", 0, 62, 150, 32);
        btnPick.Click += (_, _) => PickImage();
        var btnDefault = DialogButton("恢复默认", 158, 62, 154, 32);
        btnDefault.Click += (_, _) => RestoreDefault();

        _zoom = new SliderRow
        {
            Caption = "缩放",
            Minimum = 50,
            Maximum = 300,
            Suffix = "%",
            Location = new Point(0, 108),
            Size = new Size(288, 30),
            BackColor = Theme.Bg,
        };
        _zoom.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Zoom = _zoom.Value / 100f;
            _previewArt?.Invalidate();
            _preview.Invalidate();
        };

        _blur = new SliderRow
        {
            Caption = "模糊",
            Minimum = 0,
            Maximum = 40,
            Suffix = "px",
            Location = new Point(0, 138),
            Size = new Size(288, 30),
            BackColor = Theme.Bg,
        };
        _blur.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Blur = _blur.Value;
            _previewArt?.Invalidate();
            _preview.Invalidate();
        };

        _dim = new SliderRow
        {
            Caption = "暗度",
            Minimum = 0,
            Maximum = 85,
            Suffix = "%",
            Location = new Point(0, 168),
            Size = new Size(288, 30),
            BackColor = Theme.Bg,
        };
        _dim.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Dim = _dim.Value;
            _previewArt?.Invalidate();
            _preview.Invalidate();
        };

        var btnReset = DialogButton("重置位置", 0, 208, 150, 30);
        btnReset.Click += (_, _) => ResetPosition();

        var hint = new Label
        {
            Text = "预览中拖动图片调整位置\n滚轮以鼠标为中心缩放\n缩到 100% 以下时，空白区域用主色模糊填充",
            Location = new Point(0, 250),
            Size = new Size(288, 64),
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8),
        };

        var ok = DialogButton("确定", 0, 506, 150, 32, primary: true);
        ok.DialogResult = DialogResult.OK;
        var cancel = DialogButton("取消", 158, 506, 154, 32);
        cancel.DialogResult = DialogResult.Cancel;

        side.Controls.AddRange([
            head, colorCaption, _swatch, _swatchText,
            btnPick, btnDefault, _zoom, _blur, _dim, btnReset, hint,
            ok, cancel,
        ]);

        var previewNote = new Label
        {
            Text = "预览比例与主窗口一致（1260×800）；默认铺满，拖动图片决定显示哪一段",
            Location = new Point(18, 468),
            AutoSize = true,
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8),
        };

        Controls.Add(previewHost);
        Controls.Add(previewNote);
        Controls.Add(side);
        AcceptButton = ok;
        CancelButton = cancel;

        ReloadPreview();
    }

    private static Button DialogButton(string text, int x, int y, int w, int h, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Font(9.5f, FontStyle.Bold),
            BackColor = primary ? Theme.Accent : Theme.PanelAlt,
            ForeColor = primary ? Color.FromArgb(12, 16, 12) : Theme.Text,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(214, 250, 118) : Color.FromArgb(40, 50, 60);
        button.FlatAppearance.MouseDownBackColor = primary ? Theme.AccentDark : Theme.Border;
        return button;
    }

    private void PickImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择背景图片",
            Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var dest = BackgroundSettings.CopyCustomImage(dialog.FileName);
        if (dest is null)
        {
            MessageBox.Show(this, "这张图片无法复制或格式不支持。支持 jpg / png / bmp。",
                "背景设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _settings.ImagePath = dest;
        ApplyFactoryView();
        ReloadPreview();
    }

    private void RestoreDefault()
    {
        _settings.ImagePath = null;
        _settings.Blur = BackgroundSettings.FactoryBlur;
        _settings.Dim = BackgroundSettings.FactoryDim;
        ApplyFactoryView();
        ReloadPreview();
    }

    private void ResetPosition()
    {
        ApplyFactoryView();
        _loading = true;
        _zoom.Value = (int)Math.Round(_settings.Zoom * 100);
        _loading = false;
        _previewArt?.Invalidate();
        _preview.Invalidate();
    }

    /// <summary>回到出厂取景（缩放与位置），换了图或点重置时用。</summary>
    private void ApplyFactoryView()
    {
        _settings.Zoom = BackgroundSettings.FactoryZoom;
        _settings.OffsetX = BackgroundSettings.FactoryOffsetX;
        _settings.OffsetY = BackgroundSettings.FactoryOffsetY;
    }

    private void ReloadPreview()
    {
        _previewArt?.Dispose();
        _previewArt = BackgroundArt.TryLoad(_settings.ResolveImagePath(), _settings);
        _preview.Art = _previewArt;
        _preview.Invalidate();

        _loading = true;
        _zoom.Value = (int)Math.Round(_settings.Zoom * 100);
        _blur.Value = _settings.Blur;
        _dim.Value = _settings.Dim;
        _loading = false;

        var palette = _previewArt?.Palette ?? BackgroundPalette.Default;
        _swatch.BackColor = palette.Dominant;
        _swatchText.Text = $"#{palette.Dominant.R:X2}{palette.Dominant.G:X2}{palette.Dominant.B:X2}";
        _swatchText.ForeColor = Theme.Text;
        if (_previewArt is null)
        {
            _swatchText.Text = "未找到图片";
            _swatchText.ForeColor = Theme.Warn;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewArt?.Dispose();
            _previewArt = null;
        }
        base.Dispose(disposing);
    }
}

/// <summary>预览控件：画真实背景帧，再叠一个简化的界面占位框，方便判断图片位置。</summary>
public sealed class BackgroundPreview : Control
{
    private BackgroundArt? _art;
    private bool _dragging;
    private Point _last;

    public event EventHandler? SettingsChanged;

    public BackgroundPreview()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BackgroundArt? Art
    {
        get => _art;
        set
        {
            _art = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);

        if (_art is not null)
        {
            g.DrawImage(_art.GetFrame(ClientSize), 0, 0);
        }
        else
        {
            using var brush = new SolidBrush(Theme.TextDim);
            using var font = Theme.Font(10);
            g.DrawString("未找到背景图片\n请选择一张 jpg / png / bmp", font, brush, 24, 24);
        }

        DrawUiMask(g);
        using var border = new Pen(Theme.Border);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    private void DrawUiMask(Graphics g)
    {
        var top = (int)(Height * 0.10);
        var left = (int)(Width * 0.24);
        var right = (int)(Width * 0.27);
        var bottom = (int)(Height * 0.14);

        using var fill = new SolidBrush(Color.FromArgb(150, 16, 17, 19));
        using var line = new Pen(Color.FromArgb(180, 90, 92, 98));
        using var font = Theme.Font(7.5f);

        void Band(Rectangle rect, string text)
        {
            g.FillRectangle(fill, rect);
            g.DrawRectangle(line, rect);
            g.DrawString(text, font, Brushes.WhiteSmoke, rect.X + 6, rect.Y + 4);
        }

        Band(new Rectangle(0, 0, Width, top), "顶部栏");
        Band(new Rectangle(0, top, left, Height - top - bottom), "曲库");
        Band(new Rectangle(Width - right, top, right, Height - top - bottom), "右侧面板");
        Band(new Rectangle(left, Height - bottom, Width - left - right, bottom), "播放控制");
        Band(new Rectangle(left, top, Width - left - right, 42), "曲目信息 / 谱面");
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _art is null) return;
        _dragging = true;
        _last = e.Location;
        Capture = true;
        Cursor = Cursors.SizeAll;
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging || _art is null) return;
        DragBy(e.X - _last.X, e.Y - _last.Y);
        _last = e.Location;
    }

    /// <summary>拖动预览图。正数向右/向下，单位是像素，内部换算成视口比例。</summary>
    public void DragBy(int dx, int dy)
    {
        if (_art is null) return;
        var fx = dx / (float)Math.Max(1, Width);
        var fy = dy / (float)Math.Max(1, Height);
        _art.Settings.OffsetX = BackgroundLayout.ClampOffset(_art.Settings.OffsetX + fx);
        _art.Settings.OffsetY = BackgroundLayout.ClampOffset(_art.Settings.OffsetY + fy);
        _art.Invalidate();
        Invalidate();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Cursor = Cursors.Hand;
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_art is null) return;
        var factor = e.Delta > 0 ? 1.1f : 1 / 1.1f;
        ZoomAt(e.Location, factor);
    }

    public void ZoomAt(Point point, float factor)
    {
        if (_art is null) return;
        var oldZoom = _art.Settings.Zoom;
        var newZoom = BackgroundLayout.ClampZoom(oldZoom * factor);
        if (Math.Abs(newZoom - oldZoom) < 0.001f) return;

        var cx = Width / 2f + _art.Settings.OffsetX * Width;
        var cy = Height / 2f + _art.Settings.OffsetY * Height;
        var k = newZoom / oldZoom;
        var nx = point.X + (cx - point.X) * k;
        var ny = point.Y + (cy - point.Y) * k;

        _art.Settings.Zoom = newZoom;
        _art.Settings.OffsetX = BackgroundLayout.ClampOffset((nx - Width / 2f) / Math.Max(1, Width));
        _art.Settings.OffsetY = BackgroundLayout.ClampOffset((ny - Height / 2f) / Math.Max(1, Height));
        _art.Invalidate();
        Invalidate();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }
}
