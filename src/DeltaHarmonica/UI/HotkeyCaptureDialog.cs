namespace DeltaHarmonica.UI;

/// <summary>
/// 按键捕获对话框：按下一个 F1–F24 就返回该键，Esc 取消。
///
/// 不做输入框让用户手打"F6"：手打容易拼错，也没法拦住组合键。这里直接读真实按键。
/// </summary>
public sealed class HotkeyCaptureDialog : Form
{
    private readonly Label _lblKey;
    private readonly Label _lblWarn;
    private readonly int _forbiddenVk;

    /// <summary>选中的虚拟键码；取消时为 0。</summary>
    public int ResultVk { get; private set; }

    public HotkeyCaptureDialog(string actionName, int currentVk, int forbiddenVk)
    {
        _forbiddenVk = forbiddenVk;

        Text = "设置热键";
        Icon = AppIcon.Window;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(380, 190);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Font(9);
        KeyPreview = true;

        var hint = new Label
        {
            Text = $"按下要绑定到「{actionName}」的按键",
            Location = new Point(16, 14),
            AutoSize = true,
            ForeColor = Theme.TextDim,
        };

        _lblKey = new Label
        {
            Text = HotkeySettings.NameOf(currentVk),
            Location = new Point(16, 42),
            AutoSize = true,
            Font = Theme.Font(26, FontStyle.Bold),
            ForeColor = Theme.Accent,
        };

        _lblWarn = new Label
        {
            Text = "只支持 F1–F24，不支持 Ctrl / Alt / Shift 组合键。Esc 取消。",
            Location = new Point(16, 108),
            Size = new Size(348, 40),
            ForeColor = Theme.TextDim,
            Font = Theme.Font(8),
        };

        var cancel = new Button
        {
            Text = "取消",
            Location = new Point(272, 148),
            Size = new Size(92, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            Cursor = Cursors.Hand,
            DialogResult = DialogResult.Cancel,
        };
        cancel.FlatAppearance.BorderSize = 0;

        Controls.AddRange([hint, _lblKey, _lblWarn, cancel]);
        CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            return true;
        }

        var key = keyData & Keys.KeyCode;
        if ((keyData & Keys.Modifiers) != Keys.None)
        {
            Warn("不支持 Ctrl / Alt / Shift 组合键");
            return true;
        }

        var vk = (int)key;
        if (!HotkeySettings.IsFunctionKey(vk))
        {
            Warn("只支持 F1–F24，其他键会抢走正常输入");
            return true;
        }

        if (vk == _forbiddenVk)
        {
            Warn("这个键已经分配给另一个动作了");
            return true;
        }

        ResultVk = vk;
        DialogResult = DialogResult.OK;
        return true;
    }

    private void Warn(string message)
    {
        _lblWarn.ForeColor = Theme.Danger;
        _lblWarn.Text = message;
    }
}
