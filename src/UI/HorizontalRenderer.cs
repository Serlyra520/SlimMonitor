using SlimMonitor.src.Core;

namespace SlimMonitor
{
    /// <summary>
    /// 横版渲染器（基于列结构绘制）
    /// 完全保留原版布局，不做任何功能添加。
    /// 修复内容：
    /// 1. Render 方法签名修复（支持 panelWidth）
    /// 2. value/颜色 使用 UIUtils 统一入口 -> 升级为 MetricItem 缓存入口
    /// 3. 删除文件内重复工具函数
    /// </summary>
    public static class HorizontalRenderer
    {
        public static void Render(Graphics g, Theme t, List<Column> cols, int panelWidth)
        {
            int panelHeight = (int)g.VisibleClipBounds.Height;

            using (var bg = new SolidBrush(ThemeManager.ParseColor(t.Color.Background)))
                g.FillRectangle(bg, new Rectangle(0, 0, panelWidth, panelHeight));

            foreach (var col in cols)
                DrawColumn(g, col, t);
        }

        private static void DrawColumn(Graphics g, Column col, Theme t)
        {
            if (col.Bounds == Rectangle.Empty) return;

            // ★★★ 优化：优先使用 Layout 预计算好的 Bounds，不再重复计算 ★★★
            // 这样可以同时兼容双行模式、任务栏单行模式、以及横条单行模式

            // 1. 绘制 Top
            if (col.BoundsTop != Rectangle.Empty && col.Top != null)
            {
                DrawItem(g, col.Top, col.BoundsTop, t);
            }

            // 2. 绘制 Bottom
            if (col.BoundsBottom != Rectangle.Empty && col.Bottom != null)
            {
                DrawItem(g, col.Bottom, col.BoundsBottom, t);
            }
        }

        private static void DrawItem(Graphics g, MetricItem it, Rectangle rc, Theme t)
        {
            string value = it.GetFormattedText(false);
            Color valColor = it.GetTextColor(t);

            DrawPair(g, rc, it.Label, value, t.FontItem,
                string.IsNullOrWhiteSpace(it.Label) ? t.FontItem : t.FontValue,
                ThemeManager.ParseColor(t.Color.TextPrimary), valColor);
        }

        internal static void DrawPair(Graphics g, Rectangle bounds, string label, string value,
            Font labelFont, Font valueFont, Color text, Color number)
        {
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (string.IsNullOrWhiteSpace(label))
            {
                TextRenderer.DrawText(g, value, valueFont, bounds, number, flags);
                return;
            }

            int space = bounds.Width - TextRenderer.MeasureText(g, value, valueFont, Size.Empty, flags).Width - UIUtils.S(2);
            if (space > 0)
                TextRenderer.DrawText(g, label, labelFont, new Rectangle(bounds.X, bounds.Y, space, bounds.Height), text, flags);
            TextRenderer.DrawText(g, value, valueFont, bounds, number, flags | TextFormatFlags.Right);
        }
    }
}
