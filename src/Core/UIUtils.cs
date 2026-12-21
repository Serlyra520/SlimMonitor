using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace SlimMonitor.Core
{
    /// <summary>
    /// SlimMonitor UI Utilities (Refactored)
    /// Logic delegated to MetricUtils.
    /// This class now focuses on GDI+ Rendering helpers and Resource Management.
    /// </summary>
    public static class UIUtils
    {
        // ============================================================
        // 1. String Interning (Memory Optimization)
        // ============================================================
        private static readonly Dictionary<string, string> _stringPool = new(StringComparer.Ordinal);
        private static readonly object _poolLock = new object();

        public static string Intern(string str)
        {
            if (string.IsNullOrEmpty(str)) return string.Empty;
            lock (_poolLock)
            {
                if (_stringPool.TryGetValue(str, out var pooled)) return pooled;
                if (_stringPool.Count >= 4096 || str.Length > 256) return str;
                _stringPool[str] = str;
                return str;
            }
        }

        public static void ClearStringPool()
        {
            lock (_poolLock) _stringPool.Clear();
        }

        // ============================================================
        // 2. DPI Scaling
        // ============================================================
        public static float ScaleFactor { get; set; } = 1.0f;

        // 后台枚举结束时，用户可能已切页或关闭窗口。只在原控件的 UI 线程交付结果。
        internal static void PostToUi(this Control control, Action action)
        {
            if (!control.IsHandleCreated) return;
            try
            {
                control.BeginInvoke(() =>
                {
                    if (!control.IsDisposed && !control.Disposing) action();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) when (!control.IsHandleCreated || control.IsDisposed || control.Disposing)
            {
                // 窗口在投递前已关闭。
            }
        }

        public static int S(int px) => (int)Math.Round(px * ScaleFactor);
        public static float S(float px) => px * ScaleFactor;
        public static Size S(Size size) => new Size(S(size.Width), S(size.Height));
        public static Padding S(Padding p) => new Padding(S(p.Left), S(p.Top), S(p.Right), S(p.Bottom));

        // ============================================================
        // 3. GDI+ Resource Cache (Brushes & Fonts)
        // ============================================================
        // 界面线程借用绘图对象。跨帧持有字体的控件应自行克隆。
        private sealed class PaintCache<TKey, TValue>(int limit, Func<TKey, TValue> create)
            where TKey : notnull where TValue : IDisposable
        {
            private readonly Dictionary<TKey, (TValue Value, long Stamp)> _items = new();
            private long _stamp;
            internal TValue Get(TKey key)
            {
                if (_items.TryGetValue(key, out var entry))
                {
                    _items[key] = (entry.Value, ++_stamp);
                    return entry.Value;
                }
                if (_items.Count >= limit)
                {
                    var oldest = _items.MinBy(item => item.Value.Stamp);
                    _items.Remove(oldest.Key);
                    oldest.Value.Value.Dispose();
                }
                var value = create(key);
                _items.Add(key, (value, ++_stamp));
                return value;
            }
            internal void Clear()
            {
                foreach (var item in _items.Values) item.Value.Dispose();
                _items.Clear();
            }
        }

        private static readonly PaintCache<int, SolidBrush> BrushesByColor = new(64, argb => new SolidBrush(Color.FromArgb(argb)));
        private static readonly PaintCache<(int Color, float Width), Pen> PensByColor =
            new(32, key => new Pen(Color.FromArgb(key.Color), key.Width));
        private static readonly PaintCache<(string Family, float Size, bool Bold), Font> Fonts = new(128, key =>
        {
            var style = key.Bold ? FontStyle.Bold : FontStyle.Regular;
            try { return new Font(key.Family, key.Size, style); }
            catch (ArgumentException) { return new Font(SystemFonts.DefaultFont.FontFamily, key.Size, style); }
        });

        public static Font GetFont(string familyName, float size, bool bold) =>
            Fonts.Get((familyName, MathF.Round(Theme.SafeSize(size) * 4) / 4, bold));
        public static Pen GetPen(Color color, float width = 1) => PensByColor.Get((color.ToArgb(), width));
        public static SolidBrush GetBrush(string color) => GetBrush(ThemeManager.ParseColor(color));
        public static SolidBrush GetBrush(Color color) => BrushesByColor.Get(color.ToArgb());

        public static void ClearBrushCache()
        {
            BrushesByColor.Clear();
            PensByColor.Clear();
            Fonts.Clear();
        }

        // 4. Theme Helpers
        // ============================================================

        public static Color GetStateColor(int state, Theme t, bool isValueText = true)
        {
            if (state == MetricUtils.STATE_CRIT) return ThemeManager.ParseColor(isValueText ? t.Color.ValueCrit : t.Color.BarHigh);
            if (state == MetricUtils.STATE_WARN) return ThemeManager.ParseColor(isValueText ? t.Color.ValueWarn : t.Color.BarMid);
            return ThemeManager.ParseColor(isValueText ? t.Color.ValueSafe : t.Color.BarLow);
        }

        // ============================================================
        // 5. Drawing Helpers
        // ============================================================

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;

            if (radius <= 0)
            {
                p.AddRectangle(r);
                return p;
            }

            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;

            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRoundRect(Graphics g, Rectangle r, int radius, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            var brush = GetBrush(c);
            using var path = RoundRect(r, radius);
            g.FillPath(brush, path);
        }

        internal static void DrawBar(Graphics g, MetricItem.Display display, Theme t, Rectangle barRect)
        {
            if (barRect.Width <= 0 || barRect.Height <= 0) return;

            // Background
            using (var bgPath = RoundRect(barRect, barRect.Height / 2))
            {
                g.FillPath(GetBrush(t.Color.BarBackground), bgPath);
            }

            // 2. Value Bar
            // [Refactor] CachedPercent already includes visual correction (min 5%, max 100%) via MetricUtils.GetProgressValue
            double percent = display.Percent;
            
            int w = (int)(barRect.Width * percent);
            if (w < 1 && percent > 0) w = 1; // 绝对防御：只要有百分比，至少画1像素

            // Color
            Color barColor = GetStateColor(display.State, t, false);

            if (w > 0)
            {
                Rectangle bar = new Rectangle(barRect.X, barRect.Y, w, barRect.Height);
                if (bar.Width > 0 && bar.Height > 0)
                {
                    using (var fgPath = RoundRect(bar, bar.Height / 2))
                    g.FillPath(GetBrush(barColor), fgPath);
                }
            }
        }
    }
}
