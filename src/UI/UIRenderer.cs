using SlimMonitor.Core;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SlimMonitor
{
    public static class UIRenderer
    {
        public static void Render(Graphics g, List<GroupLayoutInfo> groups, Theme t)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            g.FillRectangle(UIUtils.GetBrush(t.Color.Background), g.VisibleClipBounds);
            if (t.Layout.ShowTitle) DrawMainTitle(g, t, groups.Count == 0 ? t.Layout.Width :
                Math.Max(t.Layout.Width, groups.Max(gr => gr.Bounds.Right) + t.Layout.Padding));

            // 3. 绘制各分组
            foreach (var gr in groups)
            {
                DrawGroupBackground(g, gr, t);
                
                // 遍历子项绘制 (不再区分 NET/DISK，统一由 Item.Style 决定)
                for (int i = 0; i < gr.Items.Count; i++)
                {
                    var it = gr.Items[i];
                    bool isLast = (i == gr.Items.Count - 1);

                    if (it.Style == MetricRenderStyle.TwoColumn)
                        DrawTwoColumnItem(g, it, t);
                    else if (it.Style == MetricRenderStyle.TextOnly) // [新增]
                        DrawTextItem(g, it, t, isLast);
                    else
                        DrawStandardItem(g, it, t);
                }
            }
        }

        private static void DrawMainTitle(Graphics g, Theme t, int width)
        {
            string title = LanguageManager.T("Title");
            if (string.IsNullOrEmpty(title) || title == "Title") return;

            // 直接使用字体高度，不需要测量
            int titleH = t.FontTitle.Height;
            
            // ★★★ [优化] 标题下方的微调间距也要随 DPI 缩放 ★★★
            int titlePadding = (int)(4 * t.Layout.LayoutScale);
            
            var titleRect = new Rectangle(t.Layout.Padding, t.Layout.Padding, width - t.Layout.Padding * 2, titleH + titlePadding);

            TextRenderer.DrawText(g, title, t.FontTitle, titleRect,
                ThemeManager.ParseColor(t.Color.TextTitle),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private static void DrawGroupBackground(Graphics g, GroupLayoutInfo gr, Theme t)
        {
            int gp = t.Layout.GroupPadding;
            
            // 绘制圆角背景
            if (!gr.Background.IsEmpty) UIUtils.FillRoundRect(g, gr.Background, t.Layout.GroupRadius, ThemeManager.ParseColor(t.Color.GroupBackground));
            if (!t.Layout.ShowGroups || gr.HideTitle) return;

            // 绘制组标题 (CPU, GPU...)
            // ★★★ 优化：直接使用缓存的 gr.Label，不再每帧调用 LanguageManager.T ★★★
            string label = string.IsNullOrEmpty(gr.Label) ? gr.GroupName : gr.Label;

            int titleH = t.FontGroup.Height;
            int titleY = gr.Bounds.Y - t.Layout.GroupTitleOffset - titleH;

            // [Fix] 修复 Windows 10 下 Emoji 显示不全的问题
            // Emoji 字符高度通常大于普通字体高度，且 TextRenderer 的 VerticalCenter 可能导致上下被裁剪
            // 解决方案：扩大绘制区域的高度，并保持中心对齐
            int extraH = (int)(8 * t.Layout.LayoutScale);
            
            // Y 向上偏移一半 extraH，高度增加 extraH，这样中心点不变
            var rectTitle = new Rectangle(gr.Bounds.X + gp, 
                System.Math.Max(0, titleY - extraH / 2), 
                gr.Bounds.Width - gp * 2, 
                titleH + extraH);

            TextRenderer.DrawText(g, label, t.FontGroup, rectTitle,
                ThemeManager.ParseColor(t.Color.TextGroup),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        /// <summary>
        /// 绘制标准项 (标签 + 数值 + 进度条)
        /// </summary>
        private static void DrawStandardItem(Graphics g, MetricItem it, Theme t)
        {
            if (it.Bounds == Rectangle.Empty) return;

            string label = it.Label;
            var display = it.Format(false);
            string valText = display.Text;
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var labelRect = it.LabelRect;
            labelRect.Width -= TextRenderer.MeasureText(g, valText, t.FontValue, Size.Empty, flags).Width + (int)(6 * t.Layout.LayoutScale);
            if (labelRect.Width > 0)
                TextRenderer.DrawText(g, label, t.FontItem, labelRect, ThemeManager.ParseColor(t.Color.TextPrimary), flags);

            Color valColor = display.TextColor(t);

            TextRenderer.DrawText(g, valText, t.FontValue, it.ValueRect,
                valColor,
                flags | TextFormatFlags.Right);

            // Bar - 注意：这里调用的是 UIUtils.DrawBar，它现在已经使用了优化的画刷逻辑
            UIUtils.DrawBar(g, display, t, it.BarRect);
        }

        /// <summary>
        /// 绘制双列项 (居中标签 + 居中数值)
        /// </summary>
        private static void DrawTwoColumnItem(Graphics g, MetricItem it, Theme t)
        {
            if (it.Bounds == Rectangle.Empty) return;

            // Label (居中顶部)
            string label = it.Label;
            
            TextRenderer.DrawText(g, label, t.FontItem, it.LabelRect,
                ThemeManager.ParseColor(t.Color.TextPrimary),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            // Value (居中底部)
            var display = it.Format(false);
            string valText = display.Text;
            Color valColor = display.TextColor(t);

            TextRenderer.DrawText(g, valText, t.FontValue, label.Length == 0 ? it.Bounds : it.ValueRect,
                valColor,
                TextFormatFlags.HorizontalCenter | (label.Length == 0 ? TextFormatFlags.VerticalCenter : TextFormatFlags.Bottom) | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        // [新增] 绘制纯文本项方法
        private static void DrawTextItem(Graphics g, MetricItem it, Theme t, bool isLast)
        {
            if (it.Bounds == Rectangle.Empty) return;

            // 1. 绘制左侧标签 (IP)
            string label = it.Label;
            TextRenderer.DrawText(g, label, t.FontItem, it.LabelRect,
                ThemeManager.ParseColor(t.Color.TextPrimary),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            // 2. 绘制右侧数值 (192.168.x.x)
            // ★★★ 修复：直接使用布局计算好的 ValueRect (已修正为全宽) ★★★
            // 优先调用 GetFormattedText 以支持单位显示
            var display = it.Format(false);
            string text = display.Text;
            
            // ★★★ 修改：字体使用 FontItem (与标签一致)，颜色保持 ValueSafe ★★★
            Color valColor = display.TextColor(t);
            TextRenderer.DrawText(g, text, t.FontItem, it.ValueRect,
                valColor, 
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            // ★★★ 修复：补充分割线 (最后一行不画) ★★★
            if (!isLast)
            {
                // 使用半透明的 BarBackground 作为分割线
                Color divColor = Color.FromArgb(100, ThemeManager.ParseColor(t.Color.BarBackground));
                
                // [优化] 使用缓存的 Pen
                var pen = UIUtils.GetPen(divColor, 1);
                
                // 线条稍微缩进一点，更美观
                int lineY = it.Bounds.Bottom - 1;
                g.DrawLine(pen, it.Bounds.Left + 5, lineY, it.Bounds.Right - 5, lineY);
            }
        }

    }
}