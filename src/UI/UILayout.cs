using SlimMonitor.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SlimMonitor
{
    /// <summary>
    /// 单个组的布局信息（名称 + 块区域 + 子项）
    /// 必须包含这个类定义，UIRenderer 才能引用它
    /// </summary>
    public class GroupLayoutInfo
    {
        public bool HideTitle { get; init; }
        internal Rectangle Background { get; set; }
        public string GroupName { get; set; }
        // ★★★ 新增：缓存组标签 (防止渲染循环重复申请字符串) ★★★
        public string Label { get; set; } = ""; 
        public Rectangle Bounds { get; set; }
        public List<MetricItem> Items { get; set; }

        public GroupLayoutInfo(string name, List<MetricItem> items)
        {
            GroupName = name;
            Items = items;
            Bounds = Rectangle.Empty;
        }
    }

    public class UILayout
    {
        private readonly Theme _t;

        public UILayout(Theme t) { _t = t; }

        public int PanelWidth { get; private set; }

        // 每列保留同一组的全部指标。以单列宽度计算可用列数，屏幕变窄时自动收列。
        public int Build(List<GroupLayoutInfo> groups, int barHeight = 4, int columns = 1, int availableWidth = int.MaxValue)
        {
            int width = Math.Max(1, _t.Layout.Width);
            int count = Math.Max(1, Math.Min(Math.Min(groups.Count, columns), availableWidth / width));
            PanelWidth = count * width;
            int full = BuildColumn(groups, barHeight, 0, groups.Count, 0);
            if (count == 1) return full;

            // 按实际高度寻找分栏点，避免指标多的组全部挤在同一列。
            int height = 0, start = 0;
            for (int i = 0; i < count; i++)
            {
                int remaining = count - i;
                int top = groups[start].Bounds.Top;
                int target = top + (groups[^1].Bounds.Bottom - top) / remaining;
                int end = remaining == 1 ? groups.Count : start + 1;
                while (end < groups.Count - remaining + 1 &&
                       Math.Abs(groups[end].Bounds.Bottom - target) <= Math.Abs(groups[end - 1].Bounds.Bottom - target))
                    end++;
                // 保留总面板宽度，各列平分原先重复的内侧留白。
                int span = PanelWidth - _t.Layout.Padding;
                int left = i * span / count;
                int right = (i + 1) * span / count;
                height = Math.Max(height, BuildColumn(groups, barHeight, start, end, left, right - left));
                start = end;
            }
            return height;
        }

        private int BuildColumn(List<GroupLayoutInfo> groups, int barHeight, int start, int end, int offset, int? stride = null)
        {
            float s = _t.Layout.LayoutScale; 
            if (s <= 0) s = 1.0f;

            // 将写死的像素值进行缩放
            int innerPad = (int)Math.Round(10 * s);      // 原本是 10
            int innerPadTotal = innerPad * 2;  // 原本是 20
            int barH = (int)Math.Round(Math.Clamp(barHeight, 0, 8) * s);
            int barBotGap = (int)Math.Round(3 * s);      // 原本是 3

            int x = offset + _t.Layout.Padding;

            int y = _t.Layout.Padding;
            int w = (stride ?? (_t.Layout.Width - _t.Layout.Padding)) - _t.Layout.Padding;
            int rowH = Math.Max(_t.FontItem.Height + _t.FontValue.Height, _t.Layout.RowHeight);
            var buffer2Col = new List<MetricItem>(2);

            // 1. 主标题占位
            string title = LanguageManager.T("Title");
            if (_t.Layout.ShowTitle && !string.IsNullOrEmpty(title) && title != "Title")
                y += _t.FontTitle.Height + (int)Math.Round(10 * s);
            bool Compact(int i) => !_t.Layout.ShowGroups || groups[i].HideTitle;
            int labelHeight = _t.FontGroup.Height + _t.Layout.GroupTitleOffset;
            GroupLayoutInfo? surface = null;
            for (int idx = start; idx < end; idx++)
            {
                var g = groups[idx];
                bool joinPrevious = idx > start && Compact(idx) && Compact(idx - 1);
                bool joinNext = idx + 1 < end && Compact(idx) && Compact(idx + 1);
                if (!Compact(idx))
                    y += idx == start ? labelHeight : Math.Max(labelHeight, _t.Layout.GroupSpacing) + _t.Layout.GroupBottom;
                else if (idx > start) y += Math.Max(0, _t.Layout.ItemGap);
                if (!joinPrevious) surface = g;
                g.Background = Rectangle.Empty;

                // --- 策略判断：是 Dashboard、双列模式还是普通模式？ ---
                bool isDashboard = g.GroupName.Equals("DASH", StringComparison.OrdinalIgnoreCase);
                
                bool isTwoColumnGroup = 
                    g.GroupName.Equals("NET", StringComparison.OrdinalIgnoreCase) || 
                    g.GroupName.Equals("DISK", StringComparison.OrdinalIgnoreCase) || 
                    g.GroupName.Equals("DATA", StringComparison.OrdinalIgnoreCase);

                int contentHeight;
                
                // ★★★ 动态调整分组内边距 ★★★
                int groupPadding = _t.Layout.GroupPadding;
                if (isDashboard)
                {
                    groupPadding = Math.Max(2, groupPadding / 2);
                }

                int topPad = joinPrevious ? 0 : groupPadding;
                int bottomPad = joinNext ? 0 : groupPadding;
                int itemY = y + topPad;

                int startItemY = itemY; // 记录起始位置用于计算总高度

                // 2. 混合布局算法 (支持 TextOnly / TwoColumn / StandardBar 混排)
                // -------------------------------------------------------------
                buffer2Col.Clear();
                int listRowH = Math.Max(Math.Max(_t.FontItem.Height, _t.FontValue.Height), (int)Math.Round(rowH * .8)); // 纯文本行高

                // 辅助函数：清空双列缓冲区
                void FlushBuffer()
                {
                    if (buffer2Col.Count == 0) return;

                    // 计算双列高度 (取标准行高)
                    int twoLineH = rowH;
                    int colWidth = buffer2Col.Count == 1 ? w : w / 2;

                    for (int i = 0; i < buffer2Col.Count; i++)
                    {
                        var it = buffer2Col[i];
                        it.Style = MetricRenderStyle.TwoColumn;

                        // i=0 -> 左列, i=1 -> 右列
                        int itemX = (i == 0) ? x : x + colWidth;
                        
                        // 区域
                        it.Bounds = new Rectangle(itemX, itemY, colWidth, twoLineH);

                        // 内部上下平分
                        int halfH = twoLineH / 2;
                        it.LabelRect = new Rectangle(itemX, itemY, colWidth, halfH);
                        it.ValueRect = new Rectangle(itemX, itemY + halfH, colWidth, twoLineH - halfH);
                    }
                    
                    // 移动 Y 轴 (双列共用一行高度)
                    itemY += twoLineH + _t.Layout.ItemGap;
                    buffer2Col.Clear();
                }

                foreach (var it in g.Items)
                {
                    // 策略 A: 纯文本 (Dashboard 组) -> 独占一行
                    if (isDashboard)
                    {
                        FlushBuffer(); // 先把之前的双列排完

                        it.Style = MetricRenderStyle.TextOnly;
                        it.Bounds = new Rectangle(x, itemY, w, listRowH);
                        var inner = new Rectangle(x + innerPad, itemY, w - innerPadTotal, listRowH);
                        it.LabelRect = inner;
                        it.ValueRect = inner;
                        
                        itemY += listRowH; // 纯文本紧凑排列，不需要额外 Gap (因为自带留白)
                    }
                    // 策略 B: 双列模式 (NET/DISK/DATA 且不是纯文本) -> 加入缓冲区
                    else if (isTwoColumnGroup)
                    {
                        buffer2Col.Add(it);
                        if (buffer2Col.Count >= 2) FlushBuffer();
                    }
                    // 策略 C: 标准进度条 -> 独占一行
                    else
                    {
                        FlushBuffer();

                        it.Style = MetricRenderStyle.StandardBar;
                        it.Bounds = new Rectangle(x, itemY, w, rowH);
                        var inner = new Rectangle(x + innerPad, itemY, w - innerPadTotal, rowH);
                        
                        int topH = barH == 0 ? inner.Height : Math.Max(1, inner.Height - barH - 2 * barBotGap);
                        var topRect = new Rectangle(inner.X, inner.Y, inner.Width, topH);
                        it.LabelRect = topRect;
                        it.ValueRect = topRect;

                        int barY = inner.Bottom - barH - barBotGap;
                        it.BarRect = new Rectangle(inner.X, barY, inner.Width, barH);

                        itemY += rowH + _t.Layout.ItemGap;
                    }
                }
                FlushBuffer(); // 收尾

                // 计算内容总高度
                contentHeight = itemY - startItemY;

                // [Fix] 移除最后一个条目多加的 ItemGap (仅针对非 Dashboard 组)
                // 恢复 1.2.4 版本的紧凑布局： Padding - Items... - Padding
                if (!isDashboard && contentHeight > 0)
                {
                    contentHeight -= _t.Layout.ItemGap;
                }

                // 3. 结算组高度
                int groupHeight = topPad + bottomPad + contentHeight;
                g.Bounds = new Rectangle(x, y, w, groupHeight);
                surface!.Background = joinPrevious ? Rectangle.Union(surface.Background, g.Bounds) : g.Bounds;
                y += groupHeight;
            }

            return y + _t.Layout.Padding; // 返回总高度
        }
    }
}