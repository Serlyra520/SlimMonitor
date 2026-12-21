using System.Diagnostics;
using System.Net.NetworkInformation;

namespace SlimMonitor.SystemServices;

// 扩展计数器单独采样，慢速设备查询不会阻塞硬件树或 WinForms 消息循环。
internal sealed class ExtendedMonitor : IDisposable
{
    private readonly WindowsCounters _idle = new(@"\LogicalDisk(*)\% Idle Time");
    private readonly WindowsCounters _read = new(@"\LogicalDisk(*)\Disk Read Bytes/sec");
    private readonly WindowsCounters _write = new(@"\LogicalDisk(*)\Disk Write Bytes/sec");
    private readonly ProcessReadings _process = new();
    private readonly Dictionary<string, NetworkProbe> _probes = new();
    private readonly object _gate = new();
    private Task _worker = Task.CompletedTask;
    private Task<Dictionary<string, double>>? _slowTask;
    private Dictionary<string, double> _slow = new();
    private volatile Dictionary<string, double> _snapshot = new();
    private long _next, _nextSlow;
    private (bool, bool, bool) _requested;
    private bool _disposed;
    private readonly CancellationTokenSource _lifetime = new();

    public double? Get(string key) => _snapshot.TryGetValue(key, out double value) && double.IsFinite(value) ? value : null;

    public void Refresh(ExtraMetric[] metrics)
    {
        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (_disposed || !_worker.IsCompleted || now < _next) return;
            if (metrics.Length == 0 && _next == 0) return;
            _next = metrics.Length == 0 ? 0 : now + 900;
            _worker = Task.Run(() =>
            {
                var result = new Dictionary<string, double>();
                try { Collect(metrics, now, result); _snapshot = result; }
                catch (Exception e) { Debug.WriteLine(e.Message); }
            });
        }
    }

    private void Collect(ExtraMetric[] metrics, long now, Dictionary<string, double> result)
    {
        bool page = metrics.Any(m => m.Kind is "PageSize" or "PageUsed");
        bool battery = metrics.Any(m => m.Kind is "Runtime" or "Cycles" or "BatteryHealth");
        bool disks = metrics.Any(m => m.Kind == "Health");
        if (_slowTask?.IsCompleted == true)
        {
            if (_slowTask.IsCompletedSuccessfully) _slow = _slowTask.Result;
            if (_slowTask.Exception != null) Debug.WriteLine(_slowTask.Exception.Message);
            _slowTask = null;
        }
        if ((page || battery || disks) && _slowTask == null && (now >= _nextSlow || _requested != (page, battery, disks)))
        {
            _requested = (page, battery, disks);
            _nextSlow = now + (page ? 5000 : 30000);
            var token = _lifetime.Token;
            _slowTask = Task.Run(() => SystemReadings.Slow(page, battery, disks, token), token);
        }
        var memory = new Dictionary<string, double>();
        if (metrics.Any(m => m.Kind is "Available" or "Commit" or "Limit" or "CommitLoad"))
            SystemReadings.Memory(memory);

        Dictionary<string, double>? Counter(string kind, WindowsCounters query)
        {
            if (metrics.Any(m => m.Kind == kind)) return query.Read();
            query.Dispose();
            return null;
        }
        var idle = Counter("Active", _idle);
        var read = Counter("ReadRate", _read);
        var write = Counter("WriteRate", _write);
        var targets = metrics.Where(m => m.Kind is "Latency" or "Loss").Select(m => m.Target).ToHashSet();
        foreach (var old in _probes.Keys.Where(k => !targets.Contains(k)).ToArray()) _probes.Remove(old);
        foreach (string address in targets)
        {
            if (!_probes.TryGetValue(address, out var probe)) _probes[address] = probe = new();
            probe.Update(address);
        }

        foreach (var metric in metrics)
        {
            double? value = null;
            try
            {
                switch (metric.Kind)
                {
                    case "Available": case "Commit": case "Limit": case "CommitLoad":
                        if (memory.TryGetValue(metric.Kind, out var bytes)) value = bytes;
                        break;
                    case "PageUsed": case "PageSize": case "Cycles": case "BatteryHealth": case "Runtime": case "Health":
                        string key = metric.Kind == "Health" ? "Health/" + metric.Target : metric.Kind;
                        if (_slow.TryGetValue(key, out var reading)) value = reading;
                        break;
                    case "Used": case "Free":
                        if (metric.Target.Length != 2 || !char.IsAsciiLetter(metric.Target[0]) || metric.Target[1] != ':') break;
                        var drive = new DriveInfo(metric.Target);
                        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) break;
                        var free = drive.TotalFreeSpace;
                        if (metric.Kind == "Free") value = free;
                        else if (drive.TotalSize > 0) value = (float)(100d * (1d - free / (double)drive.TotalSize));
                        break;
                    case "ReadRate": case "WriteRate":
                        var speed = metric.Kind == "ReadRate" ? read : write;
                        if (speed != null && speed.TryGetValue(metric.Target, out double rate)) value = rate;
                        break;
                    case "Active":
                        if (idle != null && idle.TryGetValue(metric.Target, out double percent))
                            value = (float)Math.Clamp(100 - percent, 0, 100);
                        break;
                    case "Connections": value = SystemReadings.Connections(); break;
                    case "Latency": value = _probes[metric.Target].Latency; break;
                    case "Loss": value = _probes[metric.Target].Loss; break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NetworkInformationException or ArgumentException)
            { Debug.WriteLine(e.Message); }
            if (value.HasValue) result[metric.Key] = value.Value;
        }
        _process.Read(metrics, result);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _worker.GetAwaiter().GetResult();
            try { _slowTask?.Wait(500); }
            catch (AggregateException e) { Debug.WriteLine(e.GetBaseException().Message); }
            _idle.Dispose();
            _read.Dispose();
            _write.Dispose();
            _process.Dispose();
            _lifetime.Dispose();
        }
    }
}
