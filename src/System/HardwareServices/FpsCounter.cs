using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace SlimMonitor.SystemServices;

// 直接统计图形提交事件。按进程和交换链分开计数，避免把多个窗口的帧数相加。
public sealed class FpsCounter : IDisposable
{
    private static readonly Guid DxgKrnl = new("802ec45a-1e99-4b83-9920-87c98277ba9d");
    private static readonly Guid Dxgi = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid D3d9 = new("783aca0a-790e-4d7f-8451-aa850511c6b9");
    private readonly object _lifecycle = new();
    private readonly Dictionary<int, double> _lastApi = new();
    private readonly Dictionary<(int Pid, ulong Chain, bool Kernel), StreamStats> _streams = new();
    private TraceEventSession? _session;
    private Task? _worker;
    private StreamStats? _current;
    private bool _statistics, _disposed, _reportedFormat;
    private long _retryAt;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);

    public float? GetFps()
    {
        lock (_streams) return _session == null ? null : MathF.Round(_current?.Fps ?? 0);
    }

    internal FrameWindow? CurrentFrames()
    {
        lock (_streams) return _current?.Frames;
    }

    internal void Update(bool enabled, bool statistics)
    {
        lock (_lifecycle)
        {
            if (_disposed) return;
            if (!enabled || _worker?.IsCompleted == true)
            {
                Stop();
                _retryAt = enabled ? Environment.TickCount64 + 5000 : 0;
                return;
            }
            if (_session == null)
            {
                if (Environment.TickCount64 < _retryAt) return;
                try
                {
                    Start();
                }
                catch (Exception ex)
                {
                    SlimMonitor.Core.DiagnosticsLog.Write("ETW.FPS", ex);
                    Stop();
                    _retryAt = TraceSessions.PermissionDenied(ex) ? long.MaxValue : Environment.TickCount64 + 30000;
                    return;
                }
            }

            lock (_streams) SelectCurrent(statistics);
        }
    }

    private void SelectCurrent(bool statistics)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int foreground);
        StreamStats? best = null, active = null;
        long now = Environment.TickCount64;
        foreach (var (key, stream) in _streams)
        {
            if (!statistics) stream.Frames = null;
            if (now - stream.LastArrival > 2500)
            {
                _streams.Remove(key);
                if (!key.Kernel && _lastApi.GetValueOrDefault(key.Pid) == stream.Last) _lastApi.Remove(key.Pid);
                continue;
            }
            if (key.Kernel && _lastApi.ContainsKey(key.Pid)) continue;
            stream.Sample();
            if (stream.Fps > (best?.Fps ?? 0)) best = stream;
            if (key.Pid == foreground && stream.Fps >= 10 && stream.Fps > (active?.Fps ?? 0)) active = stream;
        }
        _statistics = statistics;
        _current = active ?? best;
    }

    private void Start()
    {
        var session = _session = TraceSessions.Open("FPS");
        session.BufferSizeMB = 4;
        var source = session.Source;
        var buffer = new byte[28];
        source.AllEvents += e => Receive(session, buffer, e);
        session.EnableProvider(Dxgi, TraceEventLevel.Verbose, 0x8000000000000002,
            new TraceEventProviderOptions { EventIDsToEnable = [42] });
        session.EnableProvider(D3d9, TraceEventLevel.Verbose, 0x8000000000000002,
            new TraceEventProviderOptions { EventIDsToEnable = [1] });
        session.EnableProvider(DxgKrnl, TraceEventLevel.Verbose, 0x8000000,
            new TraceEventProviderOptions { EventIDsToEnable = [184] });
        _worker = Task.Factory.StartNew(() =>
        {
            try { source.Process(); }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
        }, TaskCreationOptions.LongRunning);
    }

    private void Receive(TraceEventSession session, byte[] buffer, TraceEvent e)
    {

        if (e.ProcessID <= 0 || e.ProcessID == Environment.ProcessId) return;
        int id = (int)e.ID;
        bool kernel = id == 184 && e.ProviderGuid == DxgKrnl;
        if (!kernel && !(id == 42 && e.ProviderGuid == Dxgi) && !(id == 1 && e.ProviderGuid == D3d9)) return;

        // DXGI/D3D9 的首列是交换链指针。内核记录以 hContext、hWindow 开头。
        int size = (kernel ? 20 : 4) + e.PointerSize;
        if (e.PointerSize is not (4 or 8) || e.Version > 1 || e.EventDataLength < size)
        {
            if (!_reportedFormat) { _reportedFormat = true; TraceSessions.ReportFormat(); }
            return;
        }
        e.EventData(buffer, 0, 0, size);
        int flags = BitConverter.ToInt32(buffer, size - 4);
        if (kernel ? flags < 0 : id == 42 && (flags & 1) != 0) return; // 失败或 DXGI_PRESENT_TEST
        int offset = kernel ? 4 : 0;
        ulong chain = e.PointerSize == 8 ? BitConverter.ToUInt64(buffer, offset) : BitConverter.ToUInt32(buffer, offset);
        lock (_streams)
        {
            if (_session != session) return;
            var key = (e.ProcessID, chain, kernel);
            double stamp = e.TimeStampRelativeMSec;
            // 同一帧可能同时出现在应用和内核事件里。仅在没有应用事件时使用内核数据。
            if (!kernel) _lastApi[e.ProcessID] = stamp;
            else if (_lastApi.TryGetValue(e.ProcessID, out double last) && stamp - last < 2000) return;
            if (!_streams.TryGetValue(key, out var stream)) _streams.Add(key, stream = new StreamStats());
            stream.Record(stamp, _statistics);
        }
    }

    private void Stop()
    {
        if (_session == null) return;
        var session = _session;
        lock (_streams)
        {
            _session = null;
            _current = null;
            _streams.Clear();
            _lastApi.Clear();
        }
        // 回调也要获取 _streams，等待工作线程时不能持有该锁。
        session.Dispose();
        _worker?.Wait(1000);
        _worker = null;
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            _disposed = true;
            Stop();
        }
    }

    internal sealed class StreamStats
    {
        private readonly Queue<double> _timestamps = new();
        public double Last { get; private set; } = -1;
        public long LastArrival { get; private set; }
        public float Fps { get; private set; }
        public FrameWindow? Frames;

        // ETW 分批投递，使用事件的原始性能计数器时间，不能按回调到达时间计算。
        public void Record(double stamp, bool statistics)
        {
            if (stamp <= Last) return;
            double delta = stamp - Last;
            if (delta > 2000)
            {
                _timestamps.Clear();
                Frames = null;
            }
            else if (statistics && Last >= 0)
                (Frames ??= new FrameWindow()).Add((float)delta);

            Last = stamp;
            LastArrival = Environment.TickCount64;
            _timestamps.Enqueue(stamp);
            while (_timestamps.Count > 2 && stamp - _timestamps.Peek() > 1000)
                _timestamps.Dequeue();
        }

        public void Sample()
        {
            Fps = _timestamps.Count >= 2 && Last - _timestamps.Peek() >= 100
                ? (float)((_timestamps.Count - 1d) * 1000 / (Last - _timestamps.Peek())) : 0;
        }
    }
}
