using SlimMonitor.src.Core;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.src.SystemServices;

// 单卡时用驱动提供的 NVML 读取常用指标，避免逐帧枚举全部 GPU 引擎和传感器。
internal sealed class NvidiaMetrics : IDisposable
{
    private nint _device;
    private bool _initialized;
    private long _retry;

    internal readonly record struct Requests(bool Power, bool Clock, bool Fan)
    {
        public Requests(Settings cfg) : this(cfg.IsAnyEnabled("GPU.Power"), cfg.IsAnyEnabled("GPU.Clock"), cfg.IsAnyEnabled("GPU.Fan")) { }
    }

    internal bool TryRead(IComputer computer, Dictionary<string, float> cache, Requests requested)
    {
        if (Environment.TickCount64 < _retry) return false;
        try
        {
            if (_device == 0)
            {
                _retry = Environment.TickCount64 + 30000;
                if (computer.Hardware.Count(g => g.HardwareType == HardwareType.GpuNvidia) != 1 || (!_initialized && nvmlInit_v2() != 0))
                    return false;
                _initialized = true;
                if (nvmlDeviceGetCount_v2(out uint count) != 0 || count != 1 ||
                    nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0)
                    return false;
                _retry = 0;
            }

            uint power = 0, clock = 0;
            var fan = new FanInfo { Version = (1u << 24) | (uint)Marshal.SizeOf<FanInfo>() };
            // 任一查询失败时整组回退，避免混用不同采样周期的读数。
            if (nvmlDeviceGetUtilizationRates(_device, out var load) != 0 || load.Gpu > 100 ||
                nvmlDeviceGetTemperature(_device, 0, out uint temp) != 0 || temp is 0 or > 150 ||
                (requested.Power && (nvmlDeviceGetPowerUsage(_device, out power) != 0 || power > 1000 * HardwareCalibration.Ceiling("GPU.Power"))) ||
                (requested.Clock && (nvmlDeviceGetClockInfo(_device, 0, out clock) != 0 || clock > HardwareCalibration.Ceiling("GPU.Clock"))) ||
                (requested.Fan && nvmlDeviceGetFanSpeedRPM(_device, ref fan) != 0) ||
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
            if (requested.Fan) cache["GPU.Fan"] = fan.Speed;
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
        _retry = 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)] private struct FanInfo { public uint Version, Index, Speed; }
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetClockInfo(nint device, uint type, out uint mhz);
    [DllImport(Lib), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetFanSpeedRPM(nint device, ref FanInfo fan);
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
