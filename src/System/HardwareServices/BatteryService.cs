using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.src.SystemServices;

public static class BatteryService
{
    public static float? GetBatteryValue(string key, Dictionary<string, ISensor> sensors)
    {
        if (!sensors.TryGetValue(key, out var sensor) || sensor.Value is not float value || !float.IsFinite(value))
            return null;
        if (key is not ("BAT.Power" or "BAT.Current") || value == 0) return value;
        if (HardwareRules.Has(sensor.Name, "discharg")) return -Math.Abs(value);
        if (HardwareRules.Has(sensor.Name, "charg")) return Math.Abs(value);
        return value;
    }
}
