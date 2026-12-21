using System.Runtime.InteropServices;
using static SlimMonitor.src.SystemServices.WindowsCounters;

namespace SlimMonitor.src.SystemServices;

// 同一帧的 CPU、磁盘和 SMB 数值来自一次 PDH 采样。每个计数器独立判断是否有效。
public sealed class PerformanceCounterManager : IDisposable
{
    private readonly object _gate = new();
    private IntPtr _query;
    private IntPtr _cpu, _cpuTime, _actual, _nominal, _percent, _read, _write, _active;
    private IntPtr _clientUp, _clientDown, _serverUp, _serverDown;
    private readonly float _baseFrequency = BaseFrequency();
    private (bool Cpu, bool Frequency, bool Disk, bool Smb) _enabled;
    private long _retry;
    private bool _collected;
    private bool _disposed;
    private float? _load, _frequency;

    public bool IsInitialized { get { lock (_gate) return !_disposed && _collected; } }
    private float _totalMemory;
    public float TotalMemoryGB { get { lock (_gate) return _totalMemory; } }
    private (float? Load, float? UsedGB) _memory;
    internal bool MemoryReady { get { lock (_gate) return _memory.Load.HasValue; } }
    private bool _primed;
    internal bool DiskReady
    {
        get { lock (_gate) return _primed && Read(_read).HasValue && Read(_write).HasValue && Read(_active).HasValue; }
    }

    private static float BaseFrequency()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("~MHz") is int mhz && mhz > 0) return mhz;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { System.Diagnostics.Debug.WriteLine(ex.Message); }
        return 2500;
    }

    public void Update(Settings cfg)
    {
        bool use = cfg.UseWinPerCounters;
        var requested = (
            Cpu: use && cfg.IsAnyEnabled("CPU.Load"),
            Frequency: use && cfg.IsAnyEnabled("CPU.Clock"),
            Disk: use && string.IsNullOrEmpty(cfg.PreferredDisk) &&
                  (cfg.IsAnyEnabled("DISK.Read") || cfg.IsAnyEnabled("DISK.Write") || cfg.IsAnyEnabled("DISK.Activity")),
            Smb: cfg.IgnoreSmbTraffic && (cfg.IsAnyEnabled("NET") || cfg.IsAnyEnabled("DATA")));
        lock (_gate)
        {
            if (_disposed) return;
            _memory = use && cfg.IsAnyEnabled("MEM.Load") ? ReadMemory() : default;
            _load = _frequency = null;
            if (requested != _enabled || (_retry != 0 && Environment.TickCount64 >= _retry))
            {
                CloseQuery();
                _enabled = requested;
                if (requested == default) return;
                if (PdhOpenQuery(null, 0, out _query) != 0)
                {
                    _retry = Environment.TickCount64 + 30000;
                    return;
                }
                if (requested.Cpu)
                {
                    _cpu = Add(@"\Processor Information(_Total)\% Processor Utility");
                    _cpuTime = Add(@"\Processor(_Total)\% Processor Time");
                }
                if (requested.Frequency)
                {
                    _actual = Add(@"\Processor Information(_Total)\Actual Frequency");
                    _nominal = Add(@"\Processor Information(_Total)\Processor Frequency");
                    _percent = Add(@"\Processor Information(_Total)\% Processor Performance");
                    if (_percent == IntPtr.Zero) _percent = Add(@"\Processor(_Total)\% Processor Performance");
                }
                if (requested.Disk)
                {
                    _read = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
                    _write = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
                    _active = Add(@"\PhysicalDisk(_Total)\% Disk Time");
                }
                if (requested.Smb)
                {
                    _clientUp = Add(@"\SMB Client Shares(_Total)\Write Bytes/sec");
                    _clientDown = Add(@"\SMB Client Shares(_Total)\Read Bytes/sec");
                    _serverUp = Add(@"\SMB Server Shares(_Total)\Sent Bytes/sec");
                    _serverDown = Add(@"\SMB Server Shares(_Total)\Received Bytes/sec");
                }
            }
            _primed = _collected;
            _collected = _query != IntPtr.Zero && PdhCollectQueryData(_query) == 0;
            if (_collected)
            {
                _retry = 0;
                if (requested.Cpu && (Read(_cpu) ?? Read(_cpuTime)) is float load) _load = Math.Clamp(load, 0, 100);
                if (requested.Frequency)
                {
                    var actual = Read(_actual);
                    _frequency = IsValidCpuFrequency(actual) ? actual : ResolveCpuFrequency(Read(_nominal), Read(_percent), _baseFrequency);
                }
            }
            else if (_query != IntPtr.Zero) { CloseQuery(); _retry = Environment.TickCount64 + 30000; }
        }
    }

    private IntPtr Add(string path) => PdhAddEnglishCounter(_query, path, 0, out var counter) == 0 ? counter : IntPtr.Zero;

    [StructLayout(LayoutKind.Sequential)]
    private struct Reading { public uint Status; public double Value; }

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Reading value);

    private float? Read(IntPtr counter)
    {
        // 保留超过 100% 的睿频百分比，CPU 占用率单独截断。
        const uint format = 0x200 | 0x8000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
        lock (_gate)
        {
            if (!_collected || counter == IntPtr.Zero ||
                PdhGetFormattedCounterValue(counter, format, IntPtr.Zero, out var sample) != 0 ||
                sample.Status > 1 || !double.IsFinite(sample.Value)) return null;
            return (float)sample.Value;
        }
    }

    public float? GetCpuLoad() { lock (_gate) return _load; }
    public float? GetCpuFreq() { lock (_gate) return _frequency; }

    private static float? ResolveCpuFrequency(float? processorFreq, float? percent, float registryFreq)
    {
        // Processor Frequency 是标称频率，优先作为性能百分比的基准，不能直接覆盖动态频率。
        float baseFreq = IsValidCpuFrequency(processorFreq) ? processorFreq!.Value : registryFreq;
        if (percent.HasValue)
        {
            if (!float.IsFinite(percent.Value) || percent.Value <= 0 || !IsValidCpuFrequency(baseFreq)) return null;
            float calculated = baseFreq * (percent.Value / 100.0f);
            return IsValidCpuFrequency(calculated) ? calculated : null;
        }

        // 只有缺失性能计数器时才回退到标称值；异常采样返回空，由上层尝试硬件传感器。
        return IsValidCpuFrequency(processorFreq) ? processorFreq : null;
    }

    private static bool IsValidCpuFrequency(float? value)
    {
        return value.HasValue &&
               value.Value > 0f &&
               value.Value < 10000f &&
               !float.IsNaN(value.Value) &&
               !float.IsInfinity(value.Value);
    }

    public (float? Load, float? UsedGB) GetMemoryData() { lock (_gate) return _memory; }

    private (float? Load, float? UsedGB) ReadMemory()
    {
        if (!SystemReadings.PhysicalMemory(out float total, out float used)) return (null, null);
        _totalMemory = total;
        return (used / total * 100, used);
    }

    public float? GetDiskRead() { lock (_gate) return _primed ? Read(_read) : null; }
    public float? GetDiskWrite() { lock (_gate) return _primed ? Read(_write) : null; }
    public float? GetDiskActive() { lock (_gate) return _primed ? Read(_active) : null; }

    public (long UpBytes, long DownBytes) GetEstimatedSmbBytes(double seconds)
    {
        const double overhead = 1.2;
        var up = (Read(_clientUp) ?? 0) + (Read(_serverUp) ?? 0);
        var down = (Read(_clientDown) ?? 0) + (Read(_serverDown) ?? 0);
        return ((long)(up * seconds * overhead), (long)(down * seconds * overhead));
    }

    private void CloseQuery()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _cpu = _cpuTime = _actual = _nominal = _percent = _read = _write = _active = IntPtr.Zero;
        _clientUp = _clientDown = _serverUp = _serverDown = IntPtr.Zero;
        _primed = _collected = false;
        _retry = 0;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CloseQuery();
        }
    }
}
