using System.Globalization;
using System.Text;

namespace SlimMonitor.src.Core;

// 采样和快照均由界面线程发起。样本写入后只读，导出可在后台进行。
internal sealed class MonitorLog
{
    internal sealed record Column(string Key, string Label, string Unit)
    {
        public override string ToString() => Label;
    }

    internal readonly record struct Sample(DateTimeOffset Time, Column[] Columns, double[] Values, int Segment)
    {
        internal int Bytes => 72 + Values.Length * sizeof(double);
    }

    private readonly List<Sample> _samples = new();
    private readonly Dictionary<string, (Column Column, double Value, int Count)> _latest = new();
    private int _first;
    private long _schemaBytes;
    internal ReadOnlySpan<Sample> Rows => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_samples)[_first..];
    internal IEnumerable<Column> LoggedColumns => _latest.Values.Select(c => c.Column);
    internal float Latest(string key) => _latest.TryGetValue(key, out var entry) ? (float)entry.Value : float.NaN;
    private static int SchemaBytes(Column[] columns) =>
        24 + columns.Sum(c => 72 + (c.Key.Length + c.Label.Length + c.Unit.Length) * 2);
    private Column[]? _columns;
    private long _bytes;
    private DateTimeOffset _next;
    private int _segment;

    internal int Version { get; private set; }
    internal int Count => _samples.Count - _first;
    internal Sample[] Snapshot() => Rows.ToArray();

    internal void ResetColumns()
    {
        _columns = null;
        _next = default;
        _segment++;
        Version++;
    }

    internal void Clear()
    {
        _samples.Clear();
        _samples.TrimExcess();
        _latest.Clear();
        _first = 0;
        _schemaBytes = _bytes = 0;
        ResetColumns();
    }

    internal static Column[] Columns(Settings cfg) => cfg.MonitorItems
        .Where(m => !m.Key.StartsWith("DASH.", StringComparison.Ordinal) &&
            (cfg.OnPanel(m) || cfg.ShowTaskbar && m.VisibleInTaskbar))
        .DistinctBy(m => m.Key).OrderBy(m => m.SortIndex).Select(m =>
        {
            var caption = cfg.CanvasActive ? cfg.Canvas.Items.FirstOrDefault(i => i.Key == m.Key)?.Label : null;
            if (string.IsNullOrWhiteSpace(caption)) caption = cfg.OnPanel(m) ? m.UserLabel : m.TaskbarLabel;
            if (string.IsNullOrWhiteSpace(caption)) caption = m.DefaultLabel;
            if (string.IsNullOrWhiteSpace(caption)) caption = m.Key;
            var unit = m.Source?.Unit.Trim() ?? MetricUtils.GetType(m.Key) switch
            {
                MetricType.Memory or MetricType.Percent => "%",
                MetricType.Temperature => "°C", MetricType.RPM => "RPM",
                MetricType.Frequency => "MHz", MetricType.Power => "W",
                MetricType.Voltage => "V", MetricType.Current => "A",
                MetricType.DataSpeed => "B/s", MetricType.DataSize => "B", MetricType.FPS => "FPS",
                _ => ""
            };
            return new Column(m.Key, caption.Trim().Replace('\r', ' ').Replace('\n', ' '), unit);
        }).ToArray();

    internal void Record(Settings cfg, Func<string, double?> read, DateTimeOffset at)
    {
        if (!cfg.LogEnabled) return;
        var interval = TimeSpan.FromSeconds(Math.Clamp(cfg.LogIntervalSeconds, 1, 3600));
        // 沿用目标采样时刻，避免采样线程的毫秒级波动使每秒一次变成每两秒一次。
        if (at < _next && at >= _next - interval && _next - at > TimeSpan.FromMilliseconds(25)) return;
        _next = _next == default || (at - _next).Duration() >= interval ? at + interval : _next + interval;
        _columns ??= Columns(cfg);
        if (_columns.Length == 0) return;
        var values = new double[_columns.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = read(_columns[i].Key) is double value && double.IsFinite(value) ? value : double.NaN;

        var sample = new Sample(at, _columns, values, _segment);
        if (Count == 0 || _samples[^1].Columns != _columns) _schemaBytes += SchemaBytes(_columns);
        for (int i = 0; i < _columns.Length; i++)
        {
            var col = _columns[i];
            _latest.TryGetValue(col.Key, out var old);
            _latest[col.Key] = (col, values[i], old.Count + 1);
        }
        _samples.Add(sample);
        _bytes += sample.Bytes;
        long limit = Math.Clamp(cfg.LogSizeMB, 1, 4096) * 1048576L;
        var from = at.AddMinutes(-Math.Clamp(cfg.LogMinutes, 1, 43200));
        while (Count > 1 && (_bytes + _schemaBytes > limit || _samples[_first].Time < from))
        {
            var old = _samples[_first];
            _samples[_first++] = default;
            _bytes -= old.Bytes;
            if (_samples[_first].Columns != old.Columns) _schemaBytes -= SchemaBytes(old.Columns);
            foreach (var col in old.Columns)
            {
                var item = _latest[col.Key];
                if (--item.Count == 0) _latest.Remove(col.Key);
                else _latest[col.Key] = item;
            }
        }
        if (_first >= Math.Max(512, Count))
        {
            _samples.RemoveRange(0, _first);
            _first = 0;
        }
        Version++;
    }

    internal static void Export(string path, Sample[] samples, string timestamp)
    {
        var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            Write(tmp, Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase), samples, timestamp);
            File.Move(tmp, path, true);
        }
        finally { File.Delete(tmp); }
    }

    private static void Write(string path, bool csv, Sample[] samples, string timestamp)
    {
        var indexes = new Dictionary<string, int>();
        var headers = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { timestamp };
        Column[]? previous = null;
        foreach (var sample in samples)
        {
            if (previous == sample.Columns) continue;
            previous = sample.Columns;
            foreach (var column in previous)
            {
                if (!indexes.TryAdd(column.Key, headers.Count)) continue;
                string title = column.Unit.Length == 0 ? column.Label : $"{column.Label} ({column.Unit})";
                string name = title;
                for (int n = 2; !names.Add(name); n++) name = $"{title} #{n}";
                headers.Add(name);
            }
        }

        using var file = new StreamWriter(path, false, new UTF8Encoding(true));
        if (csv)
        {
            file.Write(Quote(timestamp));
            foreach (string header in headers) file.Write("," + Quote(header));
            file.WriteLine();
        }
        var fields = new string?[headers.Count];
        foreach (var sample in samples)
        {
            file.Write(sample.Time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));
            Array.Clear(fields);
            for (int i = 0; i < sample.Columns.Length; i++)
                if (double.IsFinite(sample.Values[i]))
                    fields[indexes[sample.Columns[i].Key]] = sample.Values[i].ToString("G", CultureInfo.InvariantCulture);
            for (int i = 0; i < fields.Length; i++)
            {
                if (csv) file.Write("," + fields[i]);
                else if (fields[i] != null) file.Write($"  |  {headers[i]} = {fields[i]}");
            }
            file.WriteLine();
        }

        static string Quote(string text)
        {
            var start = text.AsSpan().TrimStart();
            if (text.Length != 0 && ("\t\r\n".Contains(text[0]) || !start.IsEmpty && "=+-@".Contains(start[0]))) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}
