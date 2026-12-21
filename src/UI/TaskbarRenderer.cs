using SlimMonitor.src.Core;
using System.Drawing.Text;

namespace SlimMonitor
{
    /// <summary>
    /// 任务栏渲染器（仅负责绘制，不再负责布局）
    /// </summary>
    public sealed class TaskbarRenderer : IDisposable
    {
        //private static readonly Settings _settings = Settings.Load();
        
        // 字体缓存 - 直接初始化，避免每次渲染都创建字体
        private Font? _cachedFont = null;

        // 浅色主题
        private static readonly Color LABEL_LIGHT = Color.FromArgb(20, 20, 20);
        private static readonly Color SAFE_LIGHT = src.UI.Controls.UIColors.Primary;
        private static readonly Color WARN_LIGHT = Color.FromArgb(0xB5, 0x75, 0x00);
        private static readonly Color CRIT_LIGHT = Color.FromArgb(0xC0, 0x30, 0x30);

        // 深色主题
        private static readonly Color LABEL_DARK = Color.White;
        private static readonly Color SAFE_DARK = Color.FromArgb(0x80, 0xE4, 0xD7);
        private static readonly Color WARN_DARK = Color.FromArgb(0xFF, 0xD6, 0x66);
        private static readonly Color CRIT_DARK = Color.FromArgb(0xFF, 0x66, 0x66);

        // ★★★ [新增] 自定义颜色缓存 ★★★
        private bool _useCustom = false;
        private Color _cLabel, _cSafe, _cWarn, _cCrit;

        public void Dispose() { _cachedFont?.Dispose(); _cachedFont = null; }

        internal Font ReloadStyle(Settings cfg, float factor = 1, int rowHeight = int.MaxValue)
        {
            var s = cfg.GetStyle();
            float size = s.Size;
            if (cfg.SmartStyle)
            {
                size = Math.Max(9f, MathF.Round(s.Size * factor * 2) / 2);
                var proposed = UIUtils.GetFont(s.Font, size, s.Bold);
                if (proposed.Height > rowHeight)
                    size = Math.Max(6f, MathF.Floor(size * rowHeight / proposed.Height * 2) / 2);
            }
            // 测宽和绘制使用同一个字体。独立持有副本，避免主题重载时缓存被清空。
            var next = (Font)UIUtils.GetFont(s.Font, size, s.Bold).Clone();
            _cachedFont?.Dispose();
            _cachedFont = next;

            // 颜色依然允许自定义
            _useCustom = cfg.TaskbarCustomStyle && !cfg.SmartStyle;
            if (_useCustom)
            {
                try {
                    _cLabel = ColorTranslator.FromHtml(cfg.TaskbarColorLabel);
                    _cSafe = ColorTranslator.FromHtml(cfg.TaskbarColorSafe);
                    _cWarn = ColorTranslator.FromHtml(cfg.TaskbarColorWarn);
                    _cCrit = ColorTranslator.FromHtml(cfg.TaskbarColorCrit);
                } catch {
                    // 容错：如果解析失败，回退到默认
                    _useCustom = false; 
                }
            }
            return next;
        }

        public void Render(Graphics g, List<Column> cols, bool light, Theme? palette = null)
        {
            // [防空策略] 万一还没人调用 ReloadStyle，就自己兜底初始化一次
            if (_cachedFont == null)
            {
                // 兜底：读磁盘配置（仅第一次）
                ReloadStyle(Settings.Load());
            }
            
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            // 使用传入的 light 参数，避免每次都查询系统主题瓠
            //bool light = IsSystemLight();

            foreach (var col in cols)
            {
                // ★★★ [新增]：如果只有 Top 没有 Bottom，强制使用全高绘制（居中）
                if (col.Top != null && col.Bottom == null && col.Bounds != Rectangle.Empty)
                {
                    DrawItem(g, col.Top, col.Bounds, light, palette);
                    continue; // 处理完这个特殊情况直接跳过本次循环
                }

                if (col.BoundsTop != Rectangle.Empty && col.Top != null)
                    DrawItem(g, col.Top, col.BoundsTop, light, palette);

                if (col.BoundsBottom != Rectangle.Empty && col.Bottom != null)
                    DrawItem(g, col.Bottom, col.BoundsBottom, light, palette);
            }
        }

        private void DrawItem(Graphics g, MetricItem item, Rectangle rc, bool light, Theme? palette)
        {
            // ★★★ 优化：直接使用缓存的 ShortLabel，避免每帧生成 Key 和查询字典 ★★★
            string label = item.ShortLabel;

            // ★★★ 修复：如果 ShortLabel 被显式设为空格或空，则视为隐藏标签 ★★★
            // 适用于 IP/Dashboard 文本，直接绘制 Value (左对齐)
            bool hideLabel = (string.IsNullOrEmpty(label) || label == " ");

            // 如果不是隐藏，且为空，则回退到 Label 或 Key
            if (!hideLabel)
            {
                if (string.IsNullOrEmpty(label)) label = item.Label;
                if (string.IsNullOrEmpty(label)) label = item.Key;
            }

            string value = item.GetFormattedText(true);

            // 直接使用缓存的字体，不再 new Font
            Font font = _cachedFont!;

            Color labelColor, valueColor;

            // ★★★ [修改] 颜色选择逻辑 ★★★
            if (palette != null)
            {
                labelColor = ThemeManager.ParseColor(palette.Color.TextPrimary);
                valueColor = item.GetTextColor(palette);
            }
            else if (_useCustom)
            {
                // 自定义模式：忽略系统明暗，强制使用自定义色
                labelColor = _cLabel;
                valueColor = GetCustomStateColor(item.CachedColorState);
            }
            else
            {
                // 原有模式
                labelColor = light ? LABEL_LIGHT : LABEL_DARK;
                valueColor = GetStateColor(item.CachedColorState, light);
            }

            // ★★★ 修复：如果开启了隐藏标签 (如 IP/Dashboard)，则仅绘制 Value (左对齐) ★★★
            HorizontalRenderer.DrawPair(g, rc, hideLabel ? "" : label, value, font, font, labelColor, valueColor);
        }

        // [新增] 辅助：根据状态快速获取颜色 (替代原来的 PickColor)
        private static Color GetStateColor(int state, bool light)
        {
            if (state == MetricUtils.STATE_CRIT) return light ? CRIT_LIGHT : CRIT_DARK;
            if (state == MetricUtils.STATE_WARN) return light ? WARN_LIGHT : WARN_DARK;
            return light ? SAFE_LIGHT : SAFE_DARK;
        }

        // [新增] 辅助：自定义模式
        private Color GetCustomStateColor(int state)
        {
            if (state == MetricUtils.STATE_CRIT) return _cCrit;
            if (state == MetricUtils.STATE_WARN) return _cWarn;
            return _cSafe;
        }
    }
}
