namespace DeltaHarmonica.UI;

/// <summary>
/// 快捷键设置对话框：把「开始演奏」和「停止」两个热键放在同一页，
/// 直接点大按键框再按下目标功能键即可，不需要先猜该点哪个小按钮。
///
/// 只接受 F1–F24：全局热键是系统级的，绑到字母数字会把正常打字吃掉；
/// 组合键不接受；Esc 在录制中取消本次录制，不在录制时关闭对话框。
/// </summary>
public sealed class HotkeySettingsDialog : Form
{
    private const int CaptureNone = 0;
    private const int CaptureStart = 1;
    private const int CaptureStop = 2;

    private readonly Button _keyStart;
    private readonly Button _keyStop;
    private readonly Label _lblStatus;

    private int _capturing;
    private int _startVk;
    private int _stopVk;

    /// <summary>点「确定」后的开始键虚拟键码。</summary>
    public int StartVk => _startVk;

    /// <summary>点「确定」后的停止键虚拟键码。</summary>
    public int StopVk => _stopVk;

    public HotkeySettingsDialog(int startVk, int stopVk)
    {
        _startVk = startVk;
        _stopVk = stopVk;

        Text = "快捷键设置";
        Icon = AppIcon.Window;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 320);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Font(9);
        KeyPreview = true;

        var title = new Label
        {
            Text = "全局快捷键",
            Location = new Point(20, 16),
            AutoSize = true,
            Font = Theme.Font(11, FontStyle.Bold),
            ForeColor = Theme.Accent,
        };
        var sub = new Label
        {
            Text = "点右侧按键框，然后按下新的功能键。",
            Location = new Point(20, 45),
            AutoSize = true,
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextDim,
        };

        var lblStart = new Label
        {
            Text = "开始演奏",
            Location = new Point(20, 88),
            AutoSize = true,
            Font = Theme.Font(10, FontStyle.Bold),
            ForeColor = Theme.Text,
        };
        var lblStartHint = new Label
        {
            Text = "倒计时结束后开始演奏",
            Location = new Point(20, 111),
            AutoSize = true,
            Font = Theme.Font(8),
            ForeColor = Theme.TextDim,
        };
        _keyStart = MakeKeyButton(246, 78);
        _keyStart.Click += (_, _) => BeginCapture(CaptureStart);

        var lblStop = new Label
        {
            Text = "停止",
            Location = new Point(20, 150),
            AutoSize = true,
            Font = Theme.Font(10, FontStyle.Bold),
            ForeColor = Theme.Text,
        };
        var lblStopHint = new Label
        {
            Text = "立即停止并松开所有按键",
            Location = new Point(20, 173),
            AutoSize = true,
            Font = Theme.Font(8),
            ForeColor = Theme.TextDim,
        };
        _keyStop = MakeKeyButton(246, 140);
        _keyStop.Click += (_, _) => BeginCapture(CaptureStop);

        var note = new Label
        {
            Text = "只支持 F1–F24 功能键，不支持 Ctrl / Alt / Shift 组合键；\n两个动作不能使用同一个键。录制中按 Esc 取消本次录制。",
            Location = new Point(20, 202),
            Size = new Size(404, 40),
            Font = Theme.Font(8),
            ForeColor = Theme.TextDim,
        };

        _lblStatus = new Label
        {
            Text = "",
            Location = new Point(20, 248),
            Size = new Size(404, 22),
            Font = Theme.Font(8.5f, FontStyle.Bold),
            ForeColor = Theme.Accent,
        };

        var btnReset = MakeFlatButton("恢复默认 F6 / F8", 20, 276, 146, 30);
        btnReset.Click += (_, _) => ResetDefaults();

        var btnCancel = MakeFlatButton("取消", 258, 276, 76, 30);
        btnCancel.DialogResult = DialogResult.Cancel;

        var btnOk = MakeFlatButton("确定", 342, 276, 78, 30, primary: true);
        btnOk.Click += (_, _) =>
        {
            _capturing = CaptureNone;
            RefreshKeys();
            DialogResult = DialogResult.OK;
        };

        AcceptButton = btnOk;
        CancelButton = btnCancel;

        Controls.AddRange([title, sub, lblStart, lblStartHint, _keyStart,
            lblStop, lblStopHint, _keyStop, note, _lblStatus, btnReset, btnCancel, btnOk]);
        RefreshKeys();
    }

    private static Button MakeKeyButton(int x, int y)
    {
        var button = new Button
        {
            Location = new Point(x, y),
            Size = new Size(172, 46),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Accent,
            Font = Theme.Font(15, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = false,
            AccessibleName = "按键框",
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Theme.Border;
        button.FlatAppearance.MouseOverBackColor = Theme.Panel;
        button.FlatAppearance.MouseDownBackColor = Theme.Panel;
        return button;
    }

    private static Button MakeFlatButton(string text, int x, int y, int w, int h, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Theme.Accent : Theme.PanelAlt,
            ForeColor = primary ? Color.FromArgb(20, 24, 16) : Theme.Text,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Theme.Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(178, 222, 66) : Theme.Border;
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(158, 198, 58) : Theme.Panel;
        return button;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    private void BeginCapture(int which)
    {
        _capturing = which;
        RefreshKeys();
        var action = which == CaptureStart ? "开始演奏" : "停止";
        _lblStatus.ForeColor = Theme.Accent;
        _lblStatus.Text = $"正在录制「{action}」：请按下 F1–F24 功能键（Esc 取消）";
    }

    private void ResetDefaults()
    {
        _capturing = CaptureNone;
        _startVk = HotkeySettings.DefaultStartVk;
        _stopVk = HotkeySettings.DefaultStopVk;
        RefreshKeys();
        _lblStatus.ForeColor = Theme.Accent;
        _lblStatus.Text = "已恢复默认 F6 / F8，按「确定」保存";
    }

    private void RefreshKeys()
    {
        SetKeyBox(_keyStart, _startVk, _capturing == CaptureStart);
        SetKeyBox(_keyStop, _stopVk, _capturing == CaptureStop);
    }

    private static void SetKeyBox(Button button, int vk, bool capturing)
    {
        if (capturing)
        {
            button.Text = "请按键…";
            button.Font = Theme.Font(11, FontStyle.Bold);
            button.ForeColor = Theme.Accent;
            button.BackColor = Theme.Panel;
            button.FlatAppearance.BorderColor = Theme.Accent;
        }
        else
        {
            button.Text = HotkeySettings.NameOf(vk);
            button.Font = Theme.Font(15, FontStyle.Bold);
            button.ForeColor = Theme.Accent;
            button.BackColor = Theme.PanelAlt;
            button.FlatAppearance.BorderColor = Theme.Border;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capturing != CaptureNone) return HandleCaptureKey(keyData);

        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>录制状态下处理一次按键：Esc 取消录制；只接受 F1–F24 且不能与另一个动作重复。</summary>
    internal bool HandleCaptureKey(Keys keyData)
    {
        if (_capturing == CaptureNone) return false;

        if (keyData == Keys.Escape)
        {
            _capturing = CaptureNone;
            RefreshKeys();
            _lblStatus.ForeColor = Theme.TextDim;
            _lblStatus.Text = "已取消本次录制";
            return true;
        }

        if ((keyData & Keys.Modifiers) != Keys.None)
        {
            Warn("不支持 Ctrl / Alt / Shift 组合键");
            return true;
        }

        var key = keyData & Keys.KeyCode;
        var vk = (int)key;
        if (!HotkeySettings.IsFunctionKey(vk))
        {
            Warn("只支持 F1–F24 功能键，其他键会抢走正常输入");
            return true;
        }

        var other = _capturing == CaptureStart ? _stopVk : _startVk;
        if (vk == other)
        {
            Warn($"{HotkeySettings.NameOf(vk)} 已用于另一个动作，请换一个键");
            return true;
        }

        if (_capturing == CaptureStart) _startVk = vk;
        else _stopVk = vk;
        var action = _capturing == CaptureStart ? "开始演奏" : "停止";
        _capturing = CaptureNone;
        RefreshKeys();
        _lblStatus.ForeColor = Theme.Accent;
        _lblStatus.Text = $"「{action}」已设为 {HotkeySettings.NameOf(vk)}，按「确定」保存";
        return true;
    }

    /// <summary>开发期自测：走一遍录制、校验与恢复默认，不依赖真实键盘。</summary>
    public IReadOnlyList<string> RunSelfTest()
    {
        var lines = new List<string>();
        void Check(bool ok, string what, string actual = "") =>
            lines.Add((ok ? "PASS " : "FAIL ") + what + (actual.Length > 0 ? "：" + actual : ""));

        BeginCapture(CaptureStart);
        Check(HandleCaptureKey(Keys.F7), "录制开始键时按 F7 被接收");
        Check(StartVk == 0x76 && StopVk == 0x77, "开始键改成 F7，停止键仍为 F8",
            $"{HotkeySettings.NameOf(StartVk)}/{HotkeySettings.NameOf(StopVk)}");

        BeginCapture(CaptureStop);
        Check(HandleCaptureKey(Keys.A) && StopVk == 0x77, "字母键被拒绝，停止键不变",
            HotkeySettings.NameOf(StopVk));
        Check(HandleCaptureKey(Keys.Control | Keys.F8) && StopVk == 0x77, "组合键被拒绝",
            HotkeySettings.NameOf(StopVk));
        Check(HandleCaptureKey(Keys.F7) && StopVk == 0x77, "与开始键重复的 F7 被拒绝",
            HotkeySettings.NameOf(StopVk));
        Check(HandleCaptureKey(Keys.F8) && StopVk == 0x77, "按 F8 设为停止键",
            HotkeySettings.NameOf(StopVk));

        BeginCapture(CaptureStart);
        HandleCaptureKey(Keys.F9);
        Check(StartVk == 0x78, "开始键可再改为 F9", HotkeySettings.NameOf(StartVk));
        BeginCapture(CaptureStart);
        Check(HandleCaptureKey(Keys.Escape), "录制中 Esc 被消费");
        Check(StartVk == 0x78, "Esc 只取消本次录制，不改已选按键", HotkeySettings.NameOf(StartVk));

        ResetDefaults();
        Check(StartVk == HotkeySettings.DefaultStartVk && StopVk == HotkeySettings.DefaultStopVk,
            "恢复默认回到 F6 / F8", $"{HotkeySettings.NameOf(StartVk)}/{HotkeySettings.NameOf(StopVk)}");

        return lines;
    }

    private void Warn(string message)
    {
        _lblStatus.ForeColor = Theme.Danger;
        _lblStatus.Text = message;
    }
}
