using SlimMonitor.src.UI.Controls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace SlimMonitor
{
    public class TrendChartPoint
    {
        public DateTime Time { get; set; }
        public float Avg { get; set; }
        public float Max { get; set; }
        public float Min { get; set; }
        public int Count { get; set; }
        public bool BreakBefore { get; set; }
    }

    public class TrendChartSeries
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Unit { get; set; } = "";
        public Color Color { get; set; }
        public List<TrendChartPoint> Points { get; set; } = new List<TrendChartPoint>();
    }

    public class TrendChartControl : Control
    {
        private readonly Color _gridColor = UIColors.NavHover;
        private readonly Color _axisColor = UIColors.Border;
        private readonly Color _textColor = UIColors.TextMain;
        private readonly Color _dimTextColor = UIColors.TextSub;
        private readonly Color _tooltipBack = Color.FromArgb(248, 255, 255, 255);
        private readonly List<TrendChartSeries> _series = new List<TrendChartSeries>();
        private readonly HashSet<string> _hiddenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<LegendHit> _legendHits = new List<LegendHit>();

        private DateTime[] _times = [];
        private List<TrendChartSeries> _visible = new();
        private DateTime? _hoverTime;
        private bool _pinned;
        private string? _highlightKey;
        private int _legendRows = 1;

        private readonly Dictionary<TrendChartSeries, PointF[]> _lines = new();
        private Rectangle _lineBounds;
        private (float Min, float Max) _range;
        private float? _threshold;
        public float? Threshold
        {
            get => _threshold;
            set { if (_threshold != value) { _threshold = value; _lines.Clear(); Invalidate(); } }
        }
        public string Title { get; set; } = "";
        public string EmptyText { get; set; } = "暂无历史数据";
        public string? HighlightKey => _highlightKey;

        public TrendChartControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = UIColors.CardBg;
            ForeColor = _textColor;
            Font = UIFonts.Regular(9);
            TabStop = true;
        }

        public void SetSeries(IEnumerable<TrendChartSeries> series)
        {
            _legendHits.Clear();
            _series.Clear();
            _series.AddRange(series.Where(s => s.Points.Count > 0));
            _hiddenKeys.RemoveWhere(key => !_series.Any(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)));

            if (!string.IsNullOrEmpty(_highlightKey) && !_series.Any(s => s.Key.Equals(_highlightKey, StringComparison.OrdinalIgnoreCase)))
            {
                _highlightKey = null;
            }

            RefreshVisibleSeries();
        }

        private void RefreshVisibleSeries()
        {
            _lines.Clear();
            _visible = _series.Where(s => !_hiddenKeys.Contains(s.Key)).ToList();
            if (_visible.Count == 0 && _series.Count > 0)
            {
                _hiddenKeys.Clear();
                _visible.AddRange(_series);
            }
            _times = _visible.SelectMany(s => s.Points.Select(p => p.Time)).Distinct().Order().ToArray();
            if (_hoverTime.HasValue && Array.BinarySearch(_times, _hoverTime.Value) < 0)
            {
                _pinned = false;
                _hoverTime = null;
            }
            Invalidate();
        }

        public void SetHighlightedSeries(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                if (_highlightKey == null) return;
                _highlightKey = null;
                Invalidate();
                return;
            }

            if (_hiddenKeys.Remove(key)) RefreshVisibleSeries();
            if (_highlightKey != null && _highlightKey.Equals(key, StringComparison.OrdinalIgnoreCase)) return;

            _highlightKey = key;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;

            string? legendKey = HitTestLegend(e.Location);
            if (legendKey == null)
            {
                if (GetPlotRect().Contains(e.Location) && _hoverTime.HasValue)
                {
                    Focus();
                    _pinned = !_pinned;
                    Invalidate();
                }
                return;
            }

            bool isHidden = _hiddenKeys.Contains(legendKey);
            if (!isHidden && _visible.Count <= 1) return;

            if (isHidden)
            {
                _hiddenKeys.Remove(legendKey);
            }
            else
            {
                _hiddenKeys.Add(legendKey);
                if (_highlightKey != null && _highlightKey.Equals(legendKey, StringComparison.OrdinalIgnoreCase))
                    _highlightKey = null;
            }

            RefreshVisibleSeries();
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right or Keys.Escape || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { _pinned = false; _hoverTime = null; }
            else if (_times.Length > 0 && e.KeyCode is Keys.Left or Keys.Right)
            {
                int i = _hoverTime.HasValue ? Array.BinarySearch(_times, _hoverTime.Value) : _times.Length;
                _hoverTime = _times[Math.Clamp(i + (e.KeyCode == Keys.Left ? -1 : 1), 0, _times.Length - 1)];
                _pinned = true;
            }
            else { base.OnKeyDown(e); return; }
            e.Handled = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_pinned) return;

            if (HitTestLegend(e.Location) != null)
            {
                Cursor = Cursors.Hand;
                if (_hoverTime.HasValue)
                {
                    _hoverTime = null;
                    Invalidate();
                }
                return;
            }

            Cursor = Cursors.Default;
            var visibleSeries = _visible;
            var plot = GetPlotRect();
            if (!plot.Contains(e.Location) || visibleSeries.Count == 0)
            {
                if (_hoverTime.HasValue)
                {
                    _hoverTime = null;
                    Invalidate();
                }
                return;
            }

            var times = _times;
            if (times.Length == 0) return;

            DateTime minTime = times.First();
            DateTime maxTime = times.Last();
            double span = Math.Max(1, (maxTime - minTime).TotalSeconds);
            double cursorSeconds = ((double)(e.X - plot.Left) / Math.Max(1, plot.Width)) * span;
            DateTime cursorTime = minTime.AddSeconds(cursorSeconds);
            int index = Array.BinarySearch(times, cursorTime);
            if (index < 0)
            {
                index = Math.Min(~index, times.Length - 1);
                if (index > 0 && cursorTime - times[index - 1] <= times[index] - cursorTime) index--;
            }
            DateTime nearest = times[index];

            if (_hoverTime != nearest)
            {
                _hoverTime = nearest;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_pinned) return;
            Cursor = Cursors.Default;
            if (_hoverTime.HasValue)
            {
                _hoverTime = null;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (var back = new SolidBrush(BackColor))
                g.FillRectangle(back, ClientRectangle);

            if (_series.Count == 0)
            {
                DrawEmpty(g);
                return;
            }

            DrawTitleAndLegend(g);

            var visibleSeries = _visible;
            if (visibleSeries.Count == 0)
            {
                DrawEmptyText(g);
                return;
            }

            var plot = GetPlotRect();
            if (_lineBounds != plot || _lines.Count == 0)
            {
                _lineBounds = plot;
                _lines.Clear();
                _range = GetValueRange();
            }
            var range = _range;
            var times = _times;
            if (times.Length == 0)
            {
                DrawEmptyText(g);
                return;
            }

            DateTime minTime = times.First();
            DateTime maxTime = times.Last();
            if (minTime == maxTime) maxTime = minTime.AddSeconds(1);

            DrawGrid(g, plot, range.Min, range.Max, minTime, maxTime);
            DrawThreshold(g, plot, range.Min, range.Max);
            DrawLines(g, plot, range.Min, range.Max, minTime, maxTime);
            DrawHover(g, plot, range.Min, range.Max, minTime, maxTime);
        }

        private Rectangle GetPlotRect()
        {
            int left = Width < S(520) ? S(46) : S(54);
            if (_visible.FirstOrDefault()?.Unit == "B/s") left = S(98);
            int right = S(38);
            int bottom = Height < S(280) ? S(32) : S(42);
            int top = S(48 + Math.Max(0, _legendRows - 1) * 22);

            return new Rectangle(
                left,
                top,
                Math.Max(S(80), Width - left - right),
                Math.Max(S(80), Height - top - bottom));
        }

        private void DrawEmpty(Graphics g)
        {
            using var line = new Pen(UIColors.Primary, SF(2)) { LineJoin = LineJoin.Round };
            int x = Width / 2, y = Height / 2 - S(34);
            g.DrawLines(line, new Point[] { new(x-S(30),y), new(x-S(13),y),
                new(x-S(6),y-S(15)), new(x+S(4),y+S(11)), new(x+S(11),y), new(x+S(30),y) });
            DrawEmptyText(g);
        }

        private void DrawEmptyText(Graphics g)
        {
            using var dimBrush = new SolidBrush(_dimTextColor);
            var size = g.MeasureString(EmptyText, Font);
            g.DrawString(EmptyText, Font, dimBrush, (Width - size.Width) / 2, (Height - size.Height) / 2);
        }

        private void DrawTitleAndLegend(Graphics g)
        {
            _legendHits.Clear();

            using var titleBrush = new SolidBrush(_textColor);
            using var dimBrush = new SolidBrush(_dimTextColor);
            using var titleFont = new Font(Font, FontStyle.Bold);

            if (!string.IsNullOrEmpty(Title))
                g.DrawString(Title, titleFont, titleBrush, S(16), S(12));

            int maxRight = Math.Max(S(180), Width - S(16));
            int x = string.IsNullOrEmpty(Title) ? S(12) : (int)g.MeasureString(Title, titleFont).Width + S(30);
            int y = S(13);
            int rowHeight = S(22);
            int rows = 1;

            foreach (var s in _series)
            {
                int textWidth = (int)g.MeasureString(s.Label, Font).Width;
                int itemWidth = Math.Min(S(170), Math.Max(S(82), textWidth + S(48)));

                if (x + itemWidth > maxRight && x > S(16))
                {
                    x = S(16);
                    y += rowHeight;
                    rows++;
                }

                bool hidden = _hiddenKeys.Contains(s.Key);
                bool highlighted = IsHighlighted(s);
                Color lineColor = hidden ? Color.FromArgb(80, s.Color) : s.Color;
                Color textColor = hidden ? Color.FromArgb(105, _dimTextColor) : (highlighted ? _textColor : _dimTextColor);

                using var pen = new Pen(lineColor, hidden ? Math.Max(1f, SF(1)) : Math.Max(1f, SF(2)));
                if (hidden) pen.DashStyle = DashStyle.Dot;
                g.DrawLine(pen, x, y + S(9), x + S(18), y + S(9));

                var textRect = new RectangleF(x + S(24), y - S(4), itemWidth - S(28), rowHeight);
                using var brush = new SolidBrush(textColor);
                using var format = new StringFormat
                {
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap,
                    LineAlignment = StringAlignment.Center
                };
                g.DrawString(s.Label, Font, brush, textRect, format);

                if (highlighted)
                {
                    using var border = new Pen(Color.FromArgb(120, s.Color), 1);
                    g.DrawRectangle(border, new Rectangle(x - S(4), y - S(3), itemWidth, rowHeight - S(2)));
                }

                _legendHits.Add(new LegendHit { Key = s.Key, Bounds = new Rectangle(x - S(6), y - S(5), itemWidth + S(4), rowHeight) });
                x += itemWidth + S(6);
            }

            _legendRows = Math.Max(1, rows);
        }

        private void DrawGrid(Graphics g, Rectangle plot, float minValue, float maxValue, DateTime minTime, DateTime maxTime)
        {
            using var gridPen = new Pen(_gridColor, 1);
            using var axisPen = new Pen(_axisColor, 1);
            using var textBrush = new SolidBrush(_dimTextColor);

            g.DrawLine(axisPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);

            int ySteps = plot.Height < S(180) && _visible[0].Unit != "%" ? 3 : 4;
            for (int i = 0; i <= ySteps; i++)
            {
                float y = plot.Top + plot.Height * i / (float)ySteps;
                g.DrawLine(gridPen, plot.Left, y, plot.Right, y);

                float value = maxValue - (maxValue - minValue) * i / ySteps;
                string text = _visible[0].Unit == "B/s" ? FormatSpeed(value) : FormatAxisValue(value);
                var size = g.MeasureString(text, Font);
                g.DrawString(text, Font, textBrush, plot.Left - size.Width - S(6), y - size.Height / 2);
            }

            int xSteps = plot.Width < S(360) || (maxTime - minTime).TotalDays >= 1 ? 2 : 4;
            xSteps = Math.Min(xSteps, Math.Max(1, (int)(maxTime - minTime).TotalSeconds));
            for (int i = 0; i <= xSteps; i++)
            {
                float x = plot.Left + plot.Width * i / (float)xSteps;


                DateTime t = minTime.AddSeconds((maxTime - minTime).TotalSeconds * i / xSteps);
                string label = FormatTimeLabel(t, maxTime - minTime);
                var size = g.MeasureString(label, Font);
                g.DrawString(label, Font, textBrush, x - size.Width / 2, plot.Bottom + S(8));
            }
        }

        private void DrawThreshold(Graphics g, Rectangle plot, float minValue, float maxValue)
        {
            if (!Threshold.HasValue || Threshold.Value < minValue || Threshold.Value > maxValue) return;

            float y = ValueToY(Threshold.Value, plot, minValue, maxValue);
            using var pen = new Pen(Color.FromArgb(210, 210, 75, 75), Math.Max(1f, SF(1))) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, plot.Left, y, plot.Right, y);
        }

        private void DrawLines(Graphics g, Rectangle plot, float minValue, float maxValue, DateTime minTime, DateTime maxTime)
        {
            bool hasHighlight = !string.IsNullOrEmpty(_highlightKey);
            // 悬停仅移动十字线和提示，折线坐标在数据、阈值或尺寸变化后重算。
            for (int pass = 0; pass <= (hasHighlight ? 1 : 0); pass++)
            foreach (var s in _visible)
            {
                if (s.Points.Count == 0 || IsHighlighted(s) != (pass == 1)) continue;
                if (!_lines.TryGetValue(s, out var points))
                {
                    points = new PointF[s.Points.Count];
                    for (int i = 0; i < points.Length; i++)
                    {
                        var p = s.Points[i];
                        points[i] = new PointF(TimeToX(p.Time, plot, minTime, maxTime), ValueToY(p.Avg, plot, minValue, maxValue));
                    }
                    _lines.Add(s, points);
                }

                bool highlighted = IsHighlighted(s);
                Color color = hasHighlight && !highlighted ? Color.FromArgb(95, s.Color) : s.Color;
                float width = highlighted ? Math.Max(2f, SF(3)) : Math.Max(1f, SF(2));

                if (points.Length == 1)
                {
                    using var brush = new SolidBrush(color);
                    float r = highlighted ? SF(4) : SF(3);
                    g.FillEllipse(brush, points[0].X - r, points[0].Y - r, r * 2, r * 2);
                }
                else
                {
                    using var pen = new Pen(color, width);
                    pen.LineJoin = LineJoin.Round;
                    using var path = new GraphicsPath();
                    using var dot = new SolidBrush(color);
                    int first = 0;
                    for (int i = 1; i <= points.Length; i++)
                    {
                        if (i < points.Length && !s.Points[i].BreakBefore) continue;
                        if (i - first == 1)
                            g.FillEllipse(dot, points[first].X - S(2), points[first].Y - S(2), S(4), S(4));
                        else
                        {
                            path.StartFigure();
                            path.AddLines(first == 0 && i == points.Length ? points : points[first..i]);
                        }
                        first = i;
                    }
                    if (path.PointCount > 0) g.DrawPath(pen, path);
                    var last = points[^1];
                    g.FillEllipse(dot, last.X - S(3), last.Y - S(3), S(6), S(6));
                }
            }
        }

        private void DrawHover(Graphics g, Rectangle plot, float minValue, float maxValue, DateTime minTime, DateTime maxTime)
        {
            if (!_hoverTime.HasValue) return;

            float x = TimeToX(_hoverTime.Value, plot, minTime, maxTime);
            using var linePen = new Pen(_pinned ? UIColors.Primary : UIColors.TextSub, 1);
            g.DrawLine(linePen, x, plot.Top, x, plot.Bottom);

            var rows = new List<string> { _hoverTime.Value.ToString("MM-dd HH:mm:ss") };
            foreach (var s in _visible)
            {
                int lo = 0, hi = s.Points.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (s.Points[mid].Time < _hoverTime.Value) lo = mid + 1;
                    else hi = mid;
                }
                if (lo == s.Points.Count || s.Points[lo].Time != _hoverTime.Value) continue;
                var p = s.Points[lo];
                using var marker = new SolidBrush(s.Color);
                float y = ValueToY(p.Avg, plot, minValue, maxValue);
                g.FillEllipse(marker, x - S(4), y - S(4), S(8), S(8));
                rows.Add($"{s.Label}   {FormatValue(p.Avg, s.Unit)}");
            }
            if (rows.Count <= 1) return;

            int rowHeight = Font.Height + S(6);
            float width = Math.Min(plot.Width - S(12), rows.Max(r => g.MeasureString(r, Font).Width) + S(22));
            float height = rows.Count * rowHeight + S(10);
            float left = Math.Max(plot.Left, x + width + S(12) > plot.Right ? x - width - S(12) : x + S(12));
            float top = plot.Top + S(8);

            using var path = RoundedRect(new RectangleF(left, top, width, height), S(5));
            using var bg = new SolidBrush(_tooltipBack);
            using var border = new Pen(UIColors.Border, 1);
            g.FillPath(bg, path);
            g.DrawPath(border, path);

            using var brush = new SolidBrush(_textColor);
            for (int i = 0; i < rows.Count; i++)
            {
                TextRenderer.DrawText(g, rows[i], Font, new Rectangle((int)left + S(8), (int)top + S(5) + i * rowHeight,
                    (int)width - S(16), rowHeight), _textColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        private (float Min, float Max) GetValueRange()
        {
            float min = Threshold ?? float.MaxValue;
            float max = Threshold ?? float.MinValue;
            foreach (var series in _visible)
            {
                foreach (var point in series.Points)
                {
                    min = Math.Min(min, point.Min);
                    max = Math.Max(max, point.Max);
                }
            }
            if (_visible[0].Unit == "%" && min >= 0 && max <= 100) return (0, 100);
            if (Math.Abs(max - min) < 0.01f)
            {
                max += 1;
                min -= 1;
            }

            float padding = Math.Max(1, (max - min) * 0.12f);
            min = min < 0 ? min - padding : Math.Max(0, min - padding);
            max += padding;
            return (min, max);
        }

        internal static string FormatSpeed(float bytes) => bytes < 1024
            ? $"{bytes:0.#} B/s"
            : src.Core.MetricUtils.FormatDataSize(bytes, "/s");

        private bool IsHighlighted(TrendChartSeries s)
        {
            return _highlightKey != null && s.Key.Equals(_highlightKey, StringComparison.OrdinalIgnoreCase);
        }

        private string? HitTestLegend(Point location)
        {
            foreach (var hit in _legendHits)
            {
                if (hit.Bounds.Contains(location)) return hit.Key;
            }
            return null;
        }

        private static float TimeToX(DateTime time, Rectangle plot, DateTime minTime, DateTime maxTime)
        {
            double span = Math.Max(1, (maxTime - minTime).TotalSeconds);
            double pos = (time - minTime).TotalSeconds / span;
            return plot.Left + (float)(plot.Width * pos);
        }

        private static float ValueToY(float value, Rectangle plot, float minValue, float maxValue)
        {
            float span = Math.Max(0.0001f, maxValue - minValue);
            float pos = (value - minValue) / span;
            return plot.Bottom - plot.Height * pos;
        }

        private static string FormatAxisValue(float value)
        {
            if (value >= 100) return value.ToString("0");
            if (value >= 10) return value.ToString("0.#");
            return value.ToString("0.##");
        }

        private static string FormatValue(float value, string unit)
        {
            if (unit == "B/s") return FormatSpeed(value);
            string val = value >= 100 ? value.ToString("0") : value.ToString("0.#");
            return string.IsNullOrEmpty(unit) ? val : val + unit;
        }

        private static string FormatTimeLabel(DateTime time, TimeSpan span)
        {
            return time.ToString(span.TotalDays >= 1 ? "MM-dd HH:mm" : span.TotalMinutes >= 10 ? "HH:mm" : "HH:mm:ss");
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private int S(int pixel)
        {
            return Math.Max(1, (int)Math.Round(pixel * (DeviceDpi > 0 ? DeviceDpi : 96) / 96f));
        }

        private float SF(float pixel)
        {
            return pixel * (DeviceDpi > 0 ? DeviceDpi : 96) / 96f;
        }

        private sealed class LegendHit
        {
            public string Key { get; set; } = "";
            public Rectangle Bounds { get; set; }
        }
    }
}
