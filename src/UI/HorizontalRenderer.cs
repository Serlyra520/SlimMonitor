using SlimMonitor.Core;

namespace SlimMonitor
{
    // 横向浮窗与任务栏共用文字排列，进度条仅用于浮窗。
    public static class HorizontalRenderer
    {
        public static void Render(Graphics g, Theme t, List<Column> cols, int panelWidth)
        {
            g.FillRectangle(UIUtils.GetBrush(t.Color.Background), g.VisibleClipBounds);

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
                DrawItem(g, col.Top, col.BoundsTop, col.BarTop, t);
            }

            // 2. 绘制 Bottom
            if (col.BoundsBottom != Rectangle.Empty && col.Bottom != null)
            {
                DrawItem(g, col.Bottom, col.BoundsBottom, col.BarBottom, t);
            }
        }

        private static void DrawItem(Graphics g, MetricItem it, Rectangle rc, Rectangle bar, Theme t)
        {
            var display = it.Format(false);
            string value = display.Text;
            Color valColor = display.TextColor(t);

            DrawPair(g, rc, it.Label, value, t.FontItem,
                t.FontValue,
                ThemeManager.ParseColor(t.Color.TextPrimary), valColor);
            if (!bar.IsEmpty) UIUtils.DrawBar(g, display, t, bar);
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
