using System.Diagnostics;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace SlimMonitor.SystemServices;

internal sealed class ProcessReadings : IDisposable
{
    private readonly WindowsCounters _gpu = new(@"\GPU Engine(*)\Utilization Percentage");
    private Dictionary<int, (long Started, double Cpu)> _last = new();
    private long _previousTime;
    private ProcessTraffic? _traffic;
    private long _retryTraffic;

    public void Read(ExtraMetric[] metrics, Dictionary<string, double> results)
    {
        long now = Environment.TickCount64;
        double elapsed = _previousTime == 0 ? 0 : now - _previousTime;
        _previousTime = now;
        var next = new Dictionary<int, (long, double)>();
        bool measureGpu = metrics.Any(m => m.Kind == "ProcessGpu");
        var gpu = measureGpu ? _gpu.Read() : null;
        if (!measureGpu) _gpu.Dispose();
        bool traffic = metrics.Any(m => m.Kind is "ProcessUp" or "ProcessDown");
        if (!traffic || _traffic?.Ended == true)
        {
            _traffic?.Dispose();
            _traffic = null;
        }
        if (!traffic) _retryTraffic = 0;
        if (traffic && _traffic == null && now >= _retryTraffic)
        {
            _retryTraffic = now + 30000;
            try { _traffic = new ProcessTraffic(); }
            catch (Exception e)
            {
                if (TraceSessions.PermissionDenied(e)) _retryTraffic = long.MaxValue;
                SlimMonitor.Core.DiagnosticsLog.Write("ETW.Network", e);
            }
        }

        var observed = new HashSet<int>();
        var groups = metrics.Where(m => m.IsProcess).GroupBy(m => m.Target, StringComparer.OrdinalIgnoreCase).ToArray();
        var processes = groups.Length switch
        {
            0 => Array.Empty<Process>(),
            1 => Process.GetProcessesByName(groups[0].Key),
            _ => Process.GetProcesses()
        };
        try
        {
            var lookup = processes.ToLookup(p =>
            {
                try { return p.ProcessName; }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return ""; }
            }, StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                var ids = new HashSet<int>();
                long ram = 0;
                double cpu = 0;
                bool cpuReady = false, ramReady = false;
                foreach (var p in lookup[group.Key])
                {
                    {
                        try
                        {
                            int id = p.Id;
                            ids.Add(id);
                            ram += p.WorkingSet64;
                            ramReady = true;
                            long started = p.StartTime.Ticks;
                            double total = p.TotalProcessorTime.TotalMilliseconds;
                            next[id] = (started, total);
                            if (_last.TryGetValue(id, out var last) && last.Started == started && elapsed > 0)
                            {
                                cpu += Math.Max(0, total - last.Cpu);
                                cpuReady = true;
                            }
                        }
                        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                        { Debug.WriteLine(e.Message); }
                    }
                }
                if (ids.Count == 0) continue;
                observed.UnionWith(ids);
                var rates = _traffic?.Buckets.Read(ids, elapsed);
                foreach (var metric in group)
                {
                    double? value = metric.Kind switch
                    {
                        "ProcessCpu" when cpuReady => (float)Math.Min(100, cpu * 100 / (elapsed * Environment.ProcessorCount)),
                        "ProcessRam" when ramReady => ram,
                        "ProcessGpu" when gpu != null => BusiestEngine(gpu, ids),
                        "ProcessUp" => rates?.Up,
                        "ProcessDown" => rates?.Down,
                        _ => null
                    };
                    if (value.HasValue) results[metric.Key] = value.Value;
                }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        _traffic?.Buckets.Track(observed);
        _last = next;
    }

    internal static float BusiestEngine(Dictionary<string, double> readings, HashSet<int> ids)
    {
        var engines = new Dictionary<string, double>();
        foreach (var (name, percent) in readings)
        {
            if (!name.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) continue;
            int end = name.IndexOf('_', 4);
            if (end < 0 || !int.TryParse(name.AsSpan(4, end - 4), out int id) || !ids.Contains(id)) continue;
            string engine = name[end..];
            engines[engine] = engines.GetValueOrDefault(engine) + percent;
        }
        return engines.Count == 0 ? 0 : (float)Math.Clamp(engines.Values.Max(), 0, 100);
    }

    public void Dispose()
    {
        _gpu.Dispose();
        _traffic?.Dispose();
        _traffic = null;
        _last.Clear();
    }
}

// 只汇总选中进程的 TCP/UDP 字节计数，不保存地址、报文或跟踪文件。
internal sealed class ProcessTraffic : IDisposable
{
    private readonly TraceEventSession _session = TraceSessions.Open("Net");
    internal TrafficBuckets Buckets { get; } = new();
    private readonly Task _worker;
    public bool Ended => _worker.IsCompleted;

    public ProcessTraffic()
    {
        try
        {
            _session.BufferSizeMB = 4;
            _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
            var source = _session.Source;
            var kernel = source.Kernel;
            kernel.TcpIpSend += e => Buckets.Add(e.ProcessID, e.size, 0);
            kernel.TcpIpRecv += e => Buckets.Add(e.ProcessID, 0, e.size);
            kernel.TcpIpSendIPV6 += e => Buckets.Add(e.ProcessID, e.size, 0);
            kernel.TcpIpRecvIPV6 += e => Buckets.Add(e.ProcessID, 0, e.size);
            kernel.UdpIpSend += e => Buckets.Add(e.ProcessID, e.size, 0);
            kernel.UdpIpRecv += e => Buckets.Add(e.ProcessID, 0, e.size);
            kernel.UdpIpSendIPV6 += e => Buckets.Add(e.ProcessID, e.size, 0);
            kernel.UdpIpRecvIPV6 += e => Buckets.Add(e.ProcessID, 0, e.size);
            _worker = Task.Factory.StartNew(() =>
            {
                try { source.Process(); }
                catch (Exception e) { Debug.WriteLine(e.Message); }
            }, TaskCreationOptions.LongRunning);
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _session.Dispose();
        _worker.Wait(1000);
    }
}

internal sealed class TrafficBuckets
{
    private readonly Dictionary<int, (long Up, long Down)> _counts = new();

    public void Add(int pid, long up, long down)
    {
        lock (_counts)
            if (_counts.TryGetValue(pid, out var count)) _counts[pid] = (count.Up + up, count.Down + down);
    }

    public void Track(HashSet<int> ids)
    {
        lock (_counts)
        {
            foreach (var old in _counts.Keys.Where(pid => !ids.Contains(pid)).ToArray()) _counts.Remove(old);
            foreach (int id in ids) _counts.TryAdd(id, default);
        }
    }

    public (float Up, float Down)? Read(HashSet<int> ids, double elapsed)
    {
        if (elapsed <= 0) return null;
        bool ready = false;
        long up = 0, down = 0;
        lock (_counts)
        {
            foreach (int id in ids)
            {
                if (!_counts.TryGetValue(id, out var count)) continue;
                ready = true;
                up += count.Up;
                down += count.Down;
                _counts[id] = default;
            }
        }
        return ready ? ((float)(up * 1000d / elapsed), (float)(down * 1000d / elapsed)) : null;
    }
}
