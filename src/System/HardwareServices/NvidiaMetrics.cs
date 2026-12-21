using SlimMonitor.Core;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.SystemServices;

// 显卡能唯一匹配时用驱动提供的 NVML 读取常用指标，避免逐帧枚举全部 GPU 引擎和传感器。
internal sealed class NvidiaMetrics : IDisposable
{
    private nint _device;
    private bool _initialized;
    private long _retry;
    private long _fanRetry;
    private long _fanPoll;

    internal readonly record struct Requests(bool Power, bool Clock, bool Fan)
    {
        public Requests(Settings cfg) : this(cfg.IsAnyEnabled("GPU.Power"), cfg.IsAnyEnabled("GPU.Clock"), cfg.IsAnyEnabled("GPU.Fan")) { }
    }

    internal bool TryRead(IComputer computer, Dictionary<string, float> cache, Requests requested, IHardware? selected = null, Settings? settings = null)
    {
        if (Environment.TickCount64 < _retry) return false;
        try
        {
            if (_device == 0)
            {
                _retry = Environment.TickCount64 + 30000;
                if (!_initialized && nvmlInit_v2() != 0) return false;
                _initialized = true;
                if (nvmlDeviceGetCount_v2(out uint count) != 0 || count == 0) return false;
                if (count == 1 && computer.Hardware.Count(g => g.HardwareType == HardwareType.GpuNvidia) == 1)
                {
                    if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0) return false;
                }
                else
                {
                    // 只接受两侧都能唯一确定的型号，避免用不同库的枚举次序猜测同名显卡。
                    if (selected == null || computer.Hardware.Count(g => g.HardwareType == HardwareType.GpuNvidia &&
                        string.Equals(g.Name, selected.Name, StringComparison.OrdinalIgnoreCase)) != 1) return false;
                    var name = new System.Text.StringBuilder(128);
                    nint match = 0;
                    for (uint i = 0; i < count; i++)
                    {
                        if (nvmlDeviceGetHandleByIndex_v2(i, out var device) != 0 ||
                            nvmlDeviceGetName(device, name.Clear(), 128) != 0) return false;
                        if (!name.ToString().Equals(selected.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        if (match != 0) return false;
                        match = device;
                    }
                    if (match == 0) return false;
                    _device = match;
                }
                _retry = 0;
            }

            uint power = 0, clock = 0;
            var fan = new FanInfo { Version = (1u << 24) | (uint)Marshal.SizeOf<FanInfo>() };
            // 常规查询失败时整组回退，风扇单独处理，避免混用不同采样周期的读数。
            if (nvmlDeviceGetUtilizationRates(_device, out var load) != 0 || load.Gpu > 100 ||
                nvmlDeviceGetTemperature(_device, 0, out uint temp) != 0 || temp is 0 or > 150 ||
                (requested.Power && (nvmlDeviceGetPowerUsage(_device, out power) != 0 || power > 1000 * HardwareCalibration.Ceiling("GPU.Power", settings))) ||
                (requested.Clock && (nvmlDeviceGetClockInfo(_device, 0, out clock) != 0 || clock > HardwareCalibration.Ceiling("GPU.Clock", settings))) ||
                nvmlDeviceGetMemoryInfo(_device, out var mem) != 0 || mem.Total == 0 || mem.Used > mem.Total)
            {
                Dispose();
                _retry = Environment.TickCount64 + 30000;
                return false;
            }
            cache["GPU.Load"] = load.Gpu;
            cache["GPU.Temp"] = temp;
            if (requested.Power) cache["GPU.Power"] = power / 1000f;
            if (requested.Clock) cache["GPU.Clock"] = clock;
            if (requested.Fan)
            {
                long now = Environment.TickCount64;
                if (now >= _fanRetry)
                {
                    try
                    {
                        int status = nvmlDeviceGetFanSpeedRPM(_device, ref fan);
                        if (status == 0) cache["GPU.Fan"] = fan.Speed;
                        else _fanRetry = status == 3 ? long.MaxValue : now + 30000;
                    }
                    catch (EntryPointNotFoundException) { _fanRetry = long.MaxValue; }
                }
                if (!cache.ContainsKey("GPU.Fan") && now >= _fanPoll && selected != null)
                {
                    _fanPoll = now + 3000;
                    try { selected.Update(); }
                    catch (Exception ex) { DiagnosticsLog.Write("GPU.Fan", ex); }
                }
            }
            cache["GPU.VRAM.Used"] = mem.Used / 1048576f;
            cache["GPU.VRAM.Total"] = mem.Total / 1048576f;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _retry = Environment.TickCount64 + 30000;
            return false;
        }
    }

    public void Dispose()
    {
        if (_initialized) nvmlShutdown();
        _initialized = false;
        _device = 0;
        _fanRetry = _fanPoll = 0;
        _retry = 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)] private struct FanInfo { public uint Version, Index, Speed; }
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetClockInfo(nint device, uint type, out uint mhz);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetFanSpeedRPM(nint device, ref FanInfo fan);
    [DllImport(Lib, CharSet = CharSet.Ansi, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetName(nint device, System.Text.StringBuilder name, uint capacity);
    private const string Lib = "nvml.dll";
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlInit_v2();
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlShutdown();
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization rates);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint temperature);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetPowerUsage(nint device, out uint power);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetMemoryInfo(nint device, out Memory memory);
}
