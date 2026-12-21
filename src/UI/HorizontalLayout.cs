using SlimMonitor.src.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SlimMonitor
{
    public enum LayoutMode
    {
        Horizontal,
        Taskbar
    }

    public class HorizontalLayout
    {
        private readonly Theme _t;
        private readonly LayoutMode _mode;
        private readonly Settings _settings;

        private readonly int _padding;
        private int _rowH;

        // DPI
        private readonly float _dpiScale;
        private readonly Control? _target;

        private readonly List<(MetricItem Item, string Text)> _dynamicLabels = new();
        private bool _hasBattery;
        private (bool Ac, bool Charging) _power;
        private (bool Ram, bool Vram) _capacityKnown;
        private static (bool, bool) CapacityKnown => (Settings.DetectedRamTotalGB > 0, Settings.DetectedGpuVramTotalGB > 0);

        public int PanelWidth { get; private set; }

        public HorizontalLayout(Theme t, int initialWidth, LayoutMode mode, Settings? settings = null, Control? target = null)
        {
            _t = t;
            _mode = mode;
            _settings = settings ?? Settings.Load();

            _target = target;
            _dpiScale = (target?.DeviceDpi ?? 96) / 96f;
            _padding = mode == LayoutMode.Taskbar ? (int)Math.Round(12 * _dpiScale) : t.Layout.Padding;

            if (mode == LayoutMode.Horizontal)
                _rowH = Math.Max(t.FontItem.Height, t.FontValue.Height);
            else
                _rowH = 0; // 任务栏模式稍后根据 taskbarHeight 决定

            PanelWidth = initialWidth;
        }

        /// <summary>
        /// Build：横屏/任务栏共用布局
        /// </summary>
        public int Build(List<Column> cols, int taskbarHeight = 32, Font? barFont = null, int availableWidth = int.MaxValue)
        {
            _dynamicLabels.Clear();
            _hasBattery = false;
            _capacityKnown = CapacityKnown;
            bool taskbar = _mode == LayoutMode.Taskbar;
            var style = taskbar ? _settings.GetStyle() : default;
            bool single = taskbar ? _settings.TaskbarSingleLine : _settings.HorizontalSingleLine;
            int padY = taskbar ? 0 : _padding / 2;
            if (taskbar)
            {
                barFont ??= UIUtils.GetFont(style.Font, style.Size, style.Bold);
                _rowH = single ? taskbarHeight : taskbarHeight / 2;
            }
            int gap = Math.Max(0, (int)Math.Round((taskbar ? style.Gap : _settings.HorizontalItemSpacing) * _dpiScale));
            int height = _rowH * (single ? 1 : 2);
            int limit = taskbar || _settings.HorizontalColumns <= 0 ? cols.Count : _settings.HorizontalColumns;
            int x = _padding, y = padY, count = 0;
            PanelWidth = 2 * _padding;
            using var g = _target?.IsHandleCreated == true ? _target.CreateGraphics() : null;
            foreach (var col in cols)
            {
                int width = Math.Max(MeasureMetricItem(g, col.Top, style, barFont), MeasureMetricItem(g, col.Bottom, style, barFont));
                if (!taskbar && count > 0 && (count == limit || x + width + _padding > availableWidth))
                {
                    x = _padding;
                    y += height + Math.Max(2, _t.Layout.ItemGap);
                    count = 0;
                }
                col.ColumnWidth = width;
                col.Bounds = new Rectangle(x, y, width, height);
                int shift = taskbar && !single ? Math.Min(style.VOff, Math.Max(0, _rowH - 1)) : 0;
                int top = y + (taskbar ? 1 : 0);
                col.BoundsTop = new Rectangle(x, top + shift, width, _rowH - shift);
                col.BoundsBottom = single ? Rectangle.Empty : new Rectangle(x, top + _rowH - shift, width, _rowH);
                PanelWidth = Math.Max(PanelWidth, x + width + _padding);
                x += width + gap;
                count++;
            }
            return y + height + padY;
        }

        private int MeasureMetricItem(Graphics? g, MetricItem? item, Settings.TBStyle style, Font? barFont)
        {
            if (item == null) return 0;
            if (item.TextValue != null) _dynamicLabels.Add((item, item.TextValue));
            if (item.Key.StartsWith("BAT.", StringComparison.Ordinal))
            {
                _hasBattery = true;
                _power = MetricUtils.GetPowerStatus();
            }
            int Measure(string text, Font font)
            {
                const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
                var size = new Size(int.MaxValue, int.MaxValue);
                return (g == null ? TextRenderer.MeasureText(text, font, size, flags)
                    : TextRenderer.MeasureText(g, text, font, size, flags)).Width;
            }
            var labelFont = barFont ?? _t.FontItem;
            string label = _mode == LayoutMode.Taskbar ? item.ShortLabel : item.Label;
            if (string.IsNullOrWhiteSpace(label))
            {
                string text = item.TextValue ?? GenerateSampleText(item);
                return text.Length == 0 ? 0 : Measure(text, labelFont) + 4;
            }
            int spacing = _mode == LayoutMode.Taskbar
                ? style.Inner : _settings.HorizontalInnerSpacing;
            return Measure(label, labelFont) + Measure(GenerateSampleText(item), barFont ?? _t.FontValue)
                + (int)Math.Round(spacing * _dpiScale);
        }

        private string GenerateSampleText(MetricItem item)
        {
            bool taskbar = _mode == LayoutMode.Taskbar;
            string? userFmt = taskbar ? item.BoundConfig?.UnitTaskbar : item.BoundConfig?.UnitPanel;
            if (item.BoundConfig?.Source is { } extra)
            {
                if (extra.Kind == "Health") return LanguageManager.T("Extra.Unhealthy");
                string suffix = extra.Unit switch { "B/s" => "MB/s", "B" => "MB", _ => extra.Unit };
                return "0000.00" + MetricUtils.GetDisplayUnit(item.Key, suffix, userFmt);
            }
            // 1. 优先获取 TextValue
            string val = item.TextValue ?? "";
            
            // ★★★ 优化：直接调用 GetUnitStr 获取默认单位 ★★★
            string rawUnit = MetricUtils.GetUnitStr(item.Key, 0, taskbar ? MetricUtils.UnitContext.Taskbar : MetricUtils.UnitContext.Panel);

            if (string.IsNullOrEmpty(val) && !item.Key.StartsWith("DASH.", StringComparison.OrdinalIgnoreCase))
            {
                val = MetricUtils.GetSampleValueStr(item.Key);

                // [特殊保留] 网速/硬盘仍需强制 "MB"，防止 GetUnitStr 返回 "KB" 导致宽度不够出现抖动
                var type = MetricUtils.GetType(item.Key);
                if (type == MetricType.DataSpeed || type == MetricType.DataSize)
                {
                    rawUnit = !taskbar && type == MetricType.DataSpeed ? "MB/s" : "MB";
                }
            }

            // 2. 处理显示单位 (叠加用户配置)
            string unit = MetricUtils.GetDisplayUnit(item.Key, rawUnit, userFmt);

            // 3. 拼接并生成样本 (将所有数字替换为 '0')
            // [Optimization] 使用 string.Create 避免中间数组分配 (Net 8.0+)
            bool appendUnit = !string.IsNullOrEmpty(unit) && !val.EndsWith(unit);
            int totalLen = val.Length + (appendUnit ? unit.Length : 0);
            
            return string.Create(totalLen, (val, unit, appendUnit), (span, state) =>
            {
                var (v, u, append) = state;
                int pos = 0;
                
                // 写入数值部分 (数字转0)
                foreach (char c in v)
                {
                    span[pos++] = char.IsDigit(c) ? '0' : c;
                }
                
                // 写入单位部分
                if (append)
                {
                    foreach (char c in u)
                    {
                        span[pos++] = char.IsDigit(c) ? '0' : c; 
                    }
                }
            });
        }

        // 数值列以固定样本测宽。只有实际参与测宽的文本或单位变化时才重新布局。
        internal bool NeedsLayout()
        {
            if (_capacityKnown != CapacityKnown || (_hasBattery && _power != MetricUtils.GetPowerStatus())) return true;
            foreach (var (item, text) in _dynamicLabels)
            {
                if (item.TextValue == text) continue;
                if (item.TextValue == null || item.TextValue.Length != text.Length) return true;
                for (int i = 0; i < text.Length; i++)
                    if (text[i] != item.TextValue[i] && !(char.IsDigit(text[i]) && char.IsDigit(item.TextValue[i]))) return true;
            }
            return false;
        }
    }

    public class Column
    {
        public MetricItem? Top;
        public MetricItem? Bottom;

        public int ColumnWidth;
        public Rectangle Bounds = Rectangle.Empty;

        // ★★ B 方案新增：上下行布局由 Layout 计算，不再由 Renderer 处理
        public Rectangle BoundsTop = Rectangle.Empty;
        public Rectangle BoundsBottom = Rectangle.Empty;
    }
}