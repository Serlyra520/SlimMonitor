using SlimMonitor.src.Core;

namespace SlimMonitor;

internal static class CanvasRenderer
{
    internal static Rectangle Pixels(Rectangle r, float scale) => Rectangle.Round(new RectangleF(
        r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale));

    internal static void Draw(Graphics g, CanvasLayout canvas, Theme theme, float scale,
        IReadOnlyDictionary<string, MetricItem> metrics, bool preview = false, bool automatic = false)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (!preview) g.Clear(ThemeManager.ParseColor(automatic || string.IsNullOrEmpty(canvas.Background) ? theme.Color.Background : canvas.Background));
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;
        var labelColor = ThemeManager.ParseColor(theme.Color.TextPrimary);
        int gap = Math.Max(2, (int)(scale * 6));
        float fontScale = scale * 96f / g.DpiX;
        var labelFont = UIUtils.GetFont(theme.Font.Family, (float)theme.Font.Item * fontScale, false);
        foreach (var item in canvas.Items)
        {
            if (!metrics.TryGetValue(item.Key, out var metric)) continue;
            var r = Pixels(item.Bounds, scale);
            var value = metric.Value.HasValue || metric.TextValue != null ? metric.GetFormattedText(false) : "—";
            if (!string.IsNullOrEmpty(item.Unit) && metric.Value.HasValue)
            {
                if (metric.BoundConfig?.Source is { } source) value = source.Format(metric.Value.Value, item.Unit);
                else
                {
                    string number = MetricUtils.GetValueStr(item.Key, metric.DisplayValue, false, item.Unit);
                    string unit = MetricUtils.GetUnitStr(item.Key, metric.DisplayValue, MetricUtils.UnitContext.Panel);
                    value = number + MetricUtils.GetDisplayUnit(item.Key, unit, item.Unit);
                }
            }
            var color = automatic || string.IsNullOrEmpty(item.Color) ? metric.GetTextColor(theme) : ThemeManager.ParseColor(item.Color);
            var label = string.IsNullOrEmpty(item.Label) ? metric.Label : item.Label;
            var font = UIUtils.GetFont(theme.Font.ValueFamily, item.Size * fontScale, theme.Font.Bold);
            if (item.Style == CanvasStyle.Stack)
            {
                UIUtils.FillRoundRect(g, r, Math.Min(r.Height / 2, (int)(scale * theme.Layout.GroupRadius / theme.Layout.LayoutScale)),
                    ThemeManager.ParseColor(theme.Color.GroupBackground));
                r.Inflate(-gap, -gap);
                int top = Math.Min(labelFont.Height + gap, r.Height / 2);
                TextRenderer.DrawText(g, label, labelFont, new Rectangle(r.X, r.Y, r.Width, top),
                    labelColor, flags | TextFormatFlags.HorizontalCenter);
                r.Y += top;
                r.Height -= top;
            }
            if (item.Style == CanvasStyle.Meter)
            {
                var bar = new Rectangle(r.X, r.Bottom - gap, r.Width, Math.Max(1, gap / 2));
                UIUtils.FillRoundRect(g, bar, bar.Height/2, ThemeManager.ParseColor(theme.Color.BarBackground));
                bar.Width = (int)(bar.Width * Math.Clamp(metric.CachedPercent, 0, 1));
                UIUtils.FillRoundRect(g, bar, bar.Height/2, automatic || string.IsNullOrEmpty(item.Color)
                    ? UIUtils.GetStateColor(metric.CachedColorState, theme, false) : color);
                r.Height -= gap + bar.Height;
            }
            bool pair = item.Style is CanvasStyle.Pair or CanvasStyle.Meter;
            if (pair)
            {
                int remaining = r.Width - TextRenderer.MeasureText(g, value, font, Size.Empty, flags).Width - gap;
                if (remaining > 0)
                    TextRenderer.DrawText(g, label, labelFont, new Rectangle(r.X, r.Y, remaining, r.Height), labelColor, flags);
            }
            TextRenderer.DrawText(g, value, font, r, color, flags | (pair ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter));
        }
    }
}
