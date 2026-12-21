using SlimMonitor.Core;
using SlimMonitor.UI.Controls;
using LogColumn = SlimMonitor.Core.MonitorLog.Column;
using Sample = SlimMonitor.Core.MonitorLog.Sample;

namespace SlimMonitor;

internal sealed class HardwareTrendForm : Form
{
    private readonly Settings _cfg;
    private readonly MonitorLog _log;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Panel _sidebar = new() { BackColor = UIColors.SidebarBg };
    private readonly ListBox _list = new()
    {
        DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, BorderStyle = BorderStyle.None,
        BackColor = UIColors.SidebarBg, Cursor = Cursors.Hand
    };
    private readonly TrendChartControl _chart = new();
    private readonly SlimComboBox _compare = new();
    private readonly SlimButton _record = new("", true);
    private readonly SlimButton _clear = new(T("ClearLog"));
    private readonly SlimButton _export = new(T("ExportLog"));
    private readonly Label _title = LabelFor(T("LogTitle"), 15, true);
    private readonly Label _status = LabelFor("", 9);
    private readonly Label _metrics = LabelFor(T("LoggedMetrics"), 10, true);
    private readonly Label _summary = LabelFor("", 9);
    private readonly Label _note = LabelFor(T("SessionOnly"), 9);
    private readonly Label _comparison = LabelFor(T("Compare"), 9);
    private readonly Label[] _labels = [LabelFor(T("Latest"), 9), LabelFor(T("Mean"), 9),
        LabelFor(T("Peak"), 9), LabelFor(T("Minimum"), 9)];
    private readonly Label[] _numbers = Enumerable.Range(0, 4).Select(_ => LabelFor("—", 15, true)).ToArray();
    private readonly SlimButton[] _ranges;
    private static readonly int[] Minutes = [1, 5, 30, 0];
    private int _range = 1, _version = -1;
    private bool _loading, _exporting;
    private int _zoom = 1, _offset;
    private ReadOnlySpan<Sample> Rows => _log.Rows;

    private static string T(string key) => LanguageManager.T("Editor." + key);
    private static Label LabelFor(string text, int size, bool bold = false) => new()
    {
        Text = text, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
        Font = bold ? UIFonts.Bold(size) : UIFonts.Regular(size),
        ForeColor = bold ? UIColors.TextMain : UIColors.TextSub
    };

    internal HardwareTrendForm(Settings cfg, MonitorLog log)
    {
        _cfg = cfg;
        _log = log;
        Text = T("LogTitle");
        Icon = Properties.Resources.AppIcon;
        Font = UIFonts.Regular(9);
        BackColor = Color.White;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        _ranges = [new(T("Minute1")), new(T("Minute5")), new(T("Minute30")), new(T("AllTime"))];
        MinimumSize = new Size(S(795), S(510));
        ClientSize = new Size(S(984), S(574));
        _list.AccessibleName = _metrics.Text;
        _list.DrawItem += DrawMetric;
        _list.SelectedIndexChanged += (_, _) => { if (!_loading) UpdateComparison(); };
        _compare.Inner.AccessibleName = _comparison.Text;
        _compare.Inner.SelectedIndexChanged += (_, _) => { if (!_loading) DrawSelection(); };
        _chart.AccessibleName = Text;
        _numbers[0].ForeColor = UIColors.Primary;
        _sidebar.Controls.AddRange([_metrics, _list]);
        Controls.AddRange([_sidebar, _title, _status, _record, _clear, _export, _comparison,
            _compare, _chart, _summary, _note, .. _numbers, .. _labels, .. _ranges]);
        foreach (var button in _ranges)
            button.Click += (_, _) => { _range = Array.IndexOf(_ranges, button); _zoom = 1; _offset = 0; DrawSelection(); };
        _chart.MouseWheel += (_, e) =>
        {
            if (ModifierKeys.HasFlag(Keys.Shift))
                _offset += Math.Sign(e.Delta) * Math.Max(1, _log.Count / (_zoom * 10));
            else _zoom = Math.Clamp(e.Delta > 0 ? _zoom * 2 : _zoom / 2, 1, 64);
            DrawSelection();
        };
        _chart.DoubleClick += (_, _) => { _zoom = 1; _offset = 0; DrawSelection(); };
        _record.Click += (_, _) =>
        {
            _cfg.LogEnabled = !_cfg.LogEnabled;
            _log.ResetColumns();
            _cfg.Save();
            RefreshLog();
        };
        _clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, T("ClearConfirm"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _log.Clear();
            RefreshLog();
        };
        _export.Click += async (_, _) => await Export();
        _timer.Tick += (_, _) =>
        {
            if (WindowState != FormWindowState.Minimized && _version != _log.Version) RefreshLog();
        };
        Shown += (_, _) => { RefreshLog(); _timer.Start(); };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        Arrange();
        RefreshLog();
    }

    private int S(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    private void Arrange()
    {
        if (WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        int left = Math.Clamp(w / 4, S(200), S(284)), x = left + S(22), right = w - S(22);
        int body = right - x;
        _title.SetBounds(S(22), S(14), S(160), S(42));
        int button = right;
        foreach (var b in new[] { _export, _clear, _record })
        {
            int width = S(b == _record ? 134 : 84);
            b.SetBounds(button - width, S(18), width, S(34));
            button -= width + S(8);
        }
        _status.SetBounds(_title.Right, S(18), Math.Max(0, button - _title.Right), S(34));
        _sidebar.SetBounds(0, S(70), left, h - S(70));
        _metrics.SetBounds(S(22), S(10), left - S(34), S(38));
        _list.ItemHeight = S(44);
        _list.SetBounds(S(9), S(52), left - S(13), _sidebar.Height - S(60));
        int span = Math.Min(S(74), (body - S(218)) / 4);
        for (int i = 0; i < _ranges.Length; i++)
        {
            _ranges[i].SetBounds(x + i * span, S(87), span - S(4), S(32));
            _labels[i].SetBounds(x + i * body / 4, S(139), body / 4, S(24));
            _numbers[i].SetBounds(_labels[i].Left, S(163), body / 4 - S(4), S(36));
        }
        _compare.SetBounds(right - S(144), S(88), S(144), S(30));
        _comparison.SetBounds(_compare.Left - S(70), S(87), S(68), S(32));
        _chart.SetBounds(x - S(8), S(209), body + S(16), h - S(270));
        _summary.SetBounds(x, h - S(58), body, S(24));
        _note.SetBounds(x, h - S(34), body, S(24));
    }

    private void DrawMetric(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var column = (LogColumn)_list.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var bounds = Rectangle.Inflate(e.Bounds, -S(2), -S(2));
        using var background = new SolidBrush(_list.BackColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        if (selected) UIColors.Round(e.Graphics, bounds, S(8), UIColors.NavSelected);
        var color = selected ? UIColors.Primary : UIColors.TextMain;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        string text = Format(_log.Latest(column.Key), column.Unit);
        var right = Rectangle.Inflate(bounds, -S(9), 0);
        int width = Math.Min(right.Width / 2, TextRenderer.MeasureText(text, UIFonts.Bold(9)).Width);
        TextRenderer.DrawText(e.Graphics, column.Label, selected ? UIFonts.Bold(9) : Font,
            new Rectangle(right.Left, right.Top, right.Width - width - S(4), right.Height), color, flags);
        TextRenderer.DrawText(e.Graphics, text, UIFonts.Bold(9),
            new Rectangle(right.Right - width, right.Top, width, right.Height), color, flags | TextFormatFlags.Right);
    }

    internal void RefreshLog()
    {
        bool recording = _cfg.LogEnabled;
        _record.Text = T(recording ? "StopLog" : "StartLog");
        _record.Font = UIFonts.Emphasis(_record.Text);
        _record.BackColor = recording ? UIColors.NavSelected : UIColors.Primary;
        _record.ForeColor = recording ? UIColors.Primary : Color.White;
        _status.Text = T(recording ? "Recording" : _log.Count > 0 ? "Stopped" : "NotStarted");
        _status.ForeColor = recording ? UIColors.Primary : UIColors.TextSub;
        _clear.Enabled = _export.Enabled = !_exporting && _log.Count > 0;
        if (_log.Count == 0) _chart.EmptyText = T(recording ? "WaitingLog" : "EmptyLog");
        if (_version == _log.Version) return;
        _version = _log.Version;

        if (Rows.Length == 0)
        {
            _summary.Text = string.Format(T("LogWindow"), _cfg.LogIntervalSeconds, _cfg.LogMinutes, _cfg.LogSizeMB);

        }
        else
        {
            _summary.Text = string.Format(T("SampleCount"), Rows.Length, Rows[0].Time, Rows[^1].Time);

        }
        var columns = _log.Count == 0 ? MonitorLog.Columns(_cfg) : _log.LoggedColumns.ToArray();
        if (!_list.Items.Cast<LogColumn>().SequenceEqual(columns))
        {
            var selected = (_list.SelectedItem as LogColumn)?.Key;
            _loading = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(columns);
            if (columns.Length > 0) _list.SelectedIndex = Math.Max(0, Array.FindIndex(columns, c => c.Key == selected));
            _list.EndUpdate();
            _loading = false;
            UpdateComparison();
        }
        else DrawSelection();
        _list.Invalidate();
    }

    private void UpdateComparison()
    {
        var selected = _list.SelectedItem as LogColumn;
        var previous = _compare.SelectedItem as LogColumn;
        _loading = true;
        _compare.Items.Clear();
        _compare.Items.Add(T("NoComparison"));
        if (selected != null && selected.Unit != "")
            foreach (LogColumn column in _list.Items)
                if (column.Unit == selected.Unit && column.Key != selected.Key) _compare.Items.Add(column);
        _compare.Enabled = _compare.Items.Count > 1;
        _compare.SelectedIndex = previous != null ? Math.Max(0, _compare.Items.IndexOf(previous)) : 0;
        _loading = false;
        DrawSelection();
    }

    private static string Format(float value, string unit) => !float.IsFinite(value) ? "—" :
        unit == "B/s" ? TrendChartControl.FormatSpeed(value) :
        unit == "B" ? MetricUtils.FormatDataSize(value, "") : $"{value:0.##}{unit}";

    private void DrawSelection()
    {
        for (int i = 0; i < _ranges.Length; i++)
        {
            _ranges[i].BackColor = i == _range ? UIColors.NavSelected : UIColors.MainBg;
            _ranges[i].ForeColor = i == _range ? UIColors.Primary : UIColors.TextSub;
        }
        foreach (var label in _numbers) label.Text = "—";
        _chart.Threshold = null;
        if (Rows.Length == 0 || _list.SelectedItem is not LogColumn metric) { _chart.SetSeries([]); return; }
        var start = Minutes[_range] == 0 ? DateTimeOffset.MinValue : Rows[^1].Time.AddMinutes(-Minutes[_range]);
        int first = 0, end = Rows.Length;
        while (first < end)
        {
            int mid = first + (end - first) / 2;
            if (Rows[mid].Time < start) first = mid + 1;
            else end = mid;
        }
        int count = Rows.Length - first;
        int length = Math.Min(count, Math.Max(3, count / _zoom));
        _offset = Math.Clamp(_offset, 0, count - length);
        var visible = Rows.Slice(Rows.Length - _offset - length, length);
        if (length > 0) _summary.Text = string.Format(T("SampleCount"), length, visible[0].Time, visible[^1].Time);
        var primary = BuildSeries(visible, 0, metric, UIColors.Primary);
        if (primary.Points.Count > 0)
        {
            var points = primary.Points;
            _numbers[0].Text = Format(primary.Points[^1].Last, metric.Unit);
            _numbers[1].Text = Format((float)(points.Sum(p => (double)p.Avg * p.Count) / points.Sum(p => p.Count)), metric.Unit);
            _numbers[2].Text = Format(points.Max(p => p.Max), metric.Unit);
            _numbers[3].Text = Format(points.Min(p => p.Min), metric.Unit);
        }
        if (_cfg.AlertTempEnabled && metric.Unit == "°C") _chart.Threshold = _cfg.AlertTempThreshold;
        _chart.EmptyText = T("MissingRange");
        _chart.SetSeries(_compare.SelectedItem is LogColumn other
            ? [primary, BuildSeries(visible, 0, other, UIColors.Blue)] : [primary]);
    }

    // 大时间范围只压缩绘图点，极值、均值和导出使用原始样本。
    internal static TrendChartSeries BuildSeries(ReadOnlySpan<Sample> rows, int first, LogColumn metric, Color color)
    {
        var series = new TrendChartSeries { Key = metric.Key, Label = metric.Label, Unit = metric.Unit, Color = color };
        first = Math.Clamp(first, 0, rows.Length);
        int stride = Math.Max(1, (rows.Length - first + 999) / 1000);
        LogColumn[]? previous = null;
        int index = -1, bucket = -1, segment = -1;
        TrendChartPoint? point = null;
        for (int i = first; i < rows.Length; i++)
        {
            var row = rows[i];
            if (previous != row.Columns)
            {
                previous = row.Columns;
                index = Array.FindIndex(previous, c => c.Key == metric.Key);
            }
            if (index < 0 || !double.IsFinite(row.Values[index])) { point = null; continue; }
            var value = (float)row.Values[index];
            if (point == null || bucket != i / stride || segment != row.Segment)
            {
                bool start = point == null || segment != row.Segment;
                bucket = i / stride;
                segment = row.Segment;
                point = new TrendChartPoint { Time = row.Time.LocalDateTime, Min = value, Max = value, BreakBefore = start };
                series.Points.Add(point);
            }
            point.Last = value;
            point.Count++;
            point.Avg += (value - point.Avg) / point.Count;
            point.Max = Math.Max(point.Max, value);
            point.Min = Math.Min(point.Min, value);
        }
        return series;
    }

    private async Task Export()
    {
        using var dialog = new SaveFileDialog
        {
            FileName = $"SlimMonitor-{DateTime.Now:yyyyMMdd-HHmmss}",
            Filter = "CSV (*.csv)|*.csv|LOG (*.log)|*.log", AddExtension = true,
            OverwritePrompt = true, Title = T("ExportLog")
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var snapshot = _log.Snapshot();
        string file = dialog.FileName, timestamp = T("Timestamp");
        _exporting = true;
        RefreshLog();
        try { await Task.Run(() => MonitorLog.Export(file, snapshot, timestamp)); }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { _exporting = false; if (!IsDisposed) RefreshLog(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
