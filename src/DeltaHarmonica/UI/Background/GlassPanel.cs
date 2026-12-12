using System.ComponentModel;
using System.Drawing;

namespace DeltaHarmonica.UI;

/// <summary>半透明深色面板：先画背景帧，再压一层带主色倾向的暗色。</summary>
public class GlassPanel : Panel
{
    private Color _tint = Theme.Panel;
    private int _tintAlpha = 208;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Tint
    {
        get => _tint;
        set
        {
            if (_tint == value) return;
            _tint = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int TintAlpha
    {
        get => _tintAlpha;
        set
        {
            var v = Math.Clamp(value, 0, 255);
            if (_tintAlpha == v) return;
            _tintAlpha = v;
            Invalidate();
        }
    }

    public GlassPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Color.Transparent;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Backdrop.Paint(e.Graphics, this, Tint, TintAlpha);
    }
}

/// <summary>
/// 自己不画底的面板：让父级（通常是 <see cref="GlassPanel"/>）的玻璃层透上来。
/// 用于左右面板内部的搜索行、按钮区、列表容器。
/// </summary>
public class TransparentPanel : Panel
{
    public TransparentPanel()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        DoubleBuffered = true;
    }
}
