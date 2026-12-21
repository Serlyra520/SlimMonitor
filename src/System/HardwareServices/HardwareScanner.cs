using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.src.SystemServices;

// 仅在展开来源列表或重新建图时调用，由调用方持有硬件锁。
public static class HardwareScanner
{
    public sealed record Option(string Label, string Value, string Name);

    internal static bool Automatic(string? value) => string.IsNullOrWhiteSpace(value)
        || value.Equals("Auto", StringComparison.OrdinalIgnoreCase) || value is "自动" or "自动选择";

    public static bool IsGpuHardware(IHardware hw) =>
        hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    internal static string Id(IHardware hw) => hw.Identifier?.ToString() ?? hw.Name;

    internal static bool Matches(IHardware hw, string value) =>
        !Automatic(value) && (Id(hw).Equals(value, StringComparison.OrdinalIgnoreCase)
            || hw.Name.Equals(value, StringComparison.OrdinalIgnoreCase));

    internal static IHardware? Find(IComputer computer, string value, Func<IHardware, bool> filter)
    {
        if (Automatic(value)) return null;
        IHardware? match = null;
        int count = 0;
        foreach (var hw in computer.Hardware)
        {
            if (!filter(hw)) continue;
            if (Id(hw).Equals(value, StringComparison.OrdinalIgnoreCase)) return hw;
            if (!hw.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) continue;
            match = hw;
            count++;
        }
        return count == 1 ? match : null;
    }

    public static IHardware? FindGpuByConfig(IComputer computer, string value) => Find(computer, value, IsGpuHardware);

    internal static List<Option> Devices(IComputer computer, Func<IHardware, bool> filter) =>
        Options(computer.Hardware.Where(filter).Select(hw => new Option(hw.Name, Id(hw), hw.Name)));

    private static List<Option> Options(IEnumerable<Option> source) => source
        .GroupBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
        .SelectMany(group => group.Count() == 1 ? group.AsEnumerable() :
            group.OrderBy(o => o.Value, StringComparer.OrdinalIgnoreCase)
                .Select((o, index) => o with { Label = $"{o.Label} #{index + 1}" }))
        .OrderBy(o => o.Label).ToList();

    internal static string SensorId(ISensor sensor) => sensor.Identifier.ToString();
    internal static string Label(ISensor sensor, IComputer pc)
    {
        var hw = sensor.Hardware;
        var name = hw.HardwareType == HardwareType.SuperIO
            ? pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard)?.Name ?? hw.Name
            : hw.Name;
        return $"{sensor.Name} [{name}]";
    }

    internal static IEnumerable<ISensor> BoardSensors(IHardware hw, SensorType type, bool refresh = false)
    {
        if (!IsGpuHardware(hw) && hw.HardwareType is not (HardwareType.Cpu or HardwareType.Storage or
            HardwareType.Memory or HardwareType.Network))
        {
            if (refresh)
            {
                try { hw.Update(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            foreach (var sensor in hw.Sensors)
                if (sensor.SensorType == type) yield return sensor;
        }
        foreach (var child in hw.SubHardware)
            foreach (var sensor in BoardSensors(child, type, refresh)) yield return sensor;
    }

    internal static List<Option> BoardOptions(IComputer pc, SensorType type) =>
        Options(pc.Hardware.SelectMany(hw => BoardSensors(hw, type)).Select(s =>
            new Option(Label(s, pc), SensorId(s), Label(s, pc))));

    internal static ISensor? Resolve(IEnumerable<ISensor> sensors, IComputer pc, string value)
    {
        if (Automatic(value)) return null;
        ISensor? found = null;
        int count = 0;
        foreach (var sensor in sensors)
        {
            if (string.Equals(SensorId(sensor), value, StringComparison.OrdinalIgnoreCase)) return sensor;
            // 直接比较旧版完整名称，方括号可能本身就是传感器名的一部分。
            if (value == Label(sensor, pc) || value == sensor.Name ||
                value == $"{sensor.Name} [{sensor.Hardware.Name}]" || value == $"[{sensor.Hardware.Name}] {sensor.Name}")
            {
                found = sensor;
                count++;
            }
        }
        return count == 1 ? found : null;
    }
}
