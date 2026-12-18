using SlimMonitor.src.Core;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.src.SystemServices;

// 单卡时用驱动提供的 NVML 读取常用指标，避免逐帧枚举全部 GPU 引擎和传感器。
internal sealed class NvidiaMetrics : IDisposable
{
    private nint _device;
    private bool _initialized, _unavailable;

    internal static bool Supports(Settings settings) =>
        !settings.IsAnyEnabled("GPU.Clock") && !settings.IsAnyEnabled("GPU.Fan");

    internal bool TryRead(IComputer computer, Dictionary<string, float> cache)
    {
        if (_unavailable) return false;
        try
        {
            if (!_initialized)
            {
                _unavailable = true;
                if (computer.Hardware.Count(HardwareScanner.IsGpuHardware) != 1 || nvmlInit_v2() != 0)
                    return false;
                _initialized = true;
                if (nvmlDeviceGetCount_v2(out uint count) != 0 || count != 1 ||
                    nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0)
                    return false;
                _unavailable = false;
            }

            // 任一查询失败时整组回退，避免混用不同采样周期的读数。
            if (nvmlDeviceGetUtilizationRates(_device, out var load) != 0 || load.Gpu > 100 ||
                nvmlDeviceGetTemperature(_device, 0, out uint temp) != 0 || temp is 0 or > 150 ||
                nvmlDeviceGetPowerUsage(_device, out uint power) != 0 || power > 1200000 ||
                nvmlDeviceGetMemoryInfo(_device, out var mem) != 0 || mem.Total == 0 || mem.Used > mem.Total)
            {
                _unavailable = true;
                return false;
            }
            cache["GPU.Load"] = load.Gpu;
            cache["GPU.Temp"] = temp;
            cache["GPU.Power"] = power / 1000f;
            cache["GPU.VRAM.Used"] = mem.Used / 1048576f;
            cache["GPU.VRAM.Total"] = mem.Total / 1048576f;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _unavailable = true;
            return false;
        }
    }

    public void Dispose()
    {
        if (_initialized) nvmlShutdown();
        _initialized = _unavailable = false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }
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
