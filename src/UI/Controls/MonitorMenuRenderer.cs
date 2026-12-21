using System.Drawing.Drawing2D;
using SlimMonitor.src.Core;

namespace SlimMonitor.src.UI.Controls;

internal sealed class MonitorMenuRenderer : ToolStripRenderer
{
    private static readonly Font Icons = new("Segoe MDL2 Assets", 10);
    private static readonly MonitorMenuRenderer Shared = new();

    internal static void Style(ToolStripDropDownMenu menu)
    {
        menu.SuspendLayout();
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = false;
        menu.BackColor = UIColors.CardBg;
        menu.ForeColor = UIColors.TextMain;
        menu.Renderer = Shared;
        menu.Padding = UIUtils.S(new Padding(1, 5, 1, 5));
        int textWidth = 0;
        foreach (ToolStripItem item in menu.Items)
        {
            if (item is not ToolStripMenuItem entry) continue;
            entry.Font = menu is ContextMenuStrip ? UIFonts.Emphasis(entry.Text ?? "", 9.5f) : UIFonts.For(entry.Text, 9.5f);
            int measured = TextRenderer.MeasureText(entry.Text, entry.Font).Width;
            textWidth = Math.Max(textWidth, measured);
            if (measured > UIUtils.S(332)) entry.ToolTipText = entry.Text;
            if (entry.HasDropDownItems && entry.DropDown is ToolStripDropDownMenu child) Style(child);
        }
        int width = Math.Clamp(textWidth + UIUtils.S(78), UIUtils.S(184), UIUtils.S(410));
        menu.MinimumSize = new Size(width, 0);
        menu.MaximumSize = new Size(UIUtils.S(410), 0);
        foreach (var entry in menu.Items.OfType<ToolStripMenuItem>())
        {
            entry.AutoSize = false;
            entry.Size = new Size(width - 1, Math.Max(UIUtils.S(34), entry.Font.Height + UIUtils.S(10)));
        }
        menu.ResumeLayout(true);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
        e.Graphics.Clear(UIColors.CardBg);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(UIColors.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(UIColors.Border);
        int x = UIUtils.S(14);
        e.Graphics.DrawLine(pen, x, e.Item.Height / 2, e.Item.Width - x, e.Item.Height / 2);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var rect = Rectangle.Inflate(new Rectangle(0, 0, e.Item.Width, e.Item.Height), -UIUtils.S(5), -1);
        UIColors.Round(e.Graphics, rect, UIUtils.S(7), UIColors.NavSelected);
    }

    // 标记、图标和文本共用同一套坐标，选中状态不改变菜单宽度。
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item is not ToolStripMenuItem item) { base.OnRenderItemText(e); return; }
        int width = item.Width;
        int height = item.Height, left = UIUtils.S(38), right = UIUtils.S(28);
        var ink = !item.Enabled ? UIColors.TextSub : item.Selected ? UIColors.Primary : UIColors.TextMain;
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        if (!item.Checked && item.Tag is string glyph && glyph.Length != 0)
            TextRenderer.DrawText(e.Graphics, glyph, Icons, new Rectangle(UIUtils.S(10),0,UIUtils.S(24),height),
                item.Selected ? UIColors.Primary : UIColors.TextSub, flags | TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(e.Graphics, item.Text, item.Font,
            new Rectangle(left, 0, Math.Max(0, width - left - right), height),
            ink, flags | TextFormatFlags.EndEllipsis);

        if (!item.Checked && !item.HasDropDownItems) return;
        int x = item.Checked ? UIUtils.S(22) : width - UIUtils.S(18), y = height / 2;
        int d = UIUtils.S(4);
        using var pen = new Pen(item.Checked ? UIColors.Primary : UIColors.TextSub, UIUtils.S(1.5f))
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (item.Checked)
            e.Graphics.DrawLines(pen, new Point[] { new(x-d, y), new(x-d/3,y+d*2/3), new(x+d,y-d) });
        if (item.HasDropDownItems)
        {
            x = width - UIUtils.S(18);
            pen.Color = UIColors.TextSub;
            e.Graphics.DrawLines(pen, new Point[] { new(x-d/2,y-d), new(x+d/2,y), new(x-d/2,y+d) });
        }
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Item is not ToolStripMenuItem) base.OnRenderArrow(e);
    }
}
