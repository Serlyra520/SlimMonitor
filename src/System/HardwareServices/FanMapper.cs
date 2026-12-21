using LibreHardwareMonitor.Hardware;
using static SlimMonitor.src.SystemServices.HardwareRules;

namespace SlimMonitor.src.SystemServices;

internal static class FanMapper
{
    internal static void ScanAndMapFans(IComputer pc, Settings cfg, Dictionary<string, ISensor> map)
    {
        var fans = pc.Hardware.SelectMany(h => HardwareScanner.BoardSensors(h, SensorType.Fan, true)).ToArray();
        var pump = HardwareScanner.Resolve(fans, pc, cfg.PreferredCpuPump);
        var cpu = HardwareScanner.Resolve(fans, pc, cfg.PreferredCpuFan);
        var chassis = HardwareScanner.Resolve(fans, pc, cfg.PreferredCaseFan);
        bool Free(ISensor s) => s != pump && s != cpu && s != chassis;
        static bool Pump(ISensor s) => Has(s.Name, "pump") || Has(s.Name, "water") ||
            Has(s.Name, "aio") || Has(s.Hardware.Name, "pump");
        static bool Case(ISensor s) => Has(s.Name, "rear") || Has(s.Name, "chassis") ||
            Has(s.Name, "sys") || Has(s.Name, "case");

        if (HardwareScanner.Automatic(cfg.PreferredCpuPump))
            pump = fans.FirstOrDefault(s => Free(s) && Pump(s));
        if (HardwareScanner.Automatic(cfg.PreferredCpuFan))
            cpu = fans.Where(s => Free(s) && !Pump(s) && !Case(s))
                .OrderByDescending(s => Has(s.Name, "cpu")).ThenByDescending(s => s.Hardware.HardwareType == HardwareType.Cooler)
                .ThenByDescending(s => s.Value > 0).FirstOrDefault();
        if (HardwareScanner.Automatic(cfg.PreferredCaseFan))
            chassis = fans.Where(s => Free(s) && !Pump(s)).OrderByDescending(Case)
                .ThenByDescending(s => s.Value > 0).FirstOrDefault();

        if (cpu != null) map["CPU.Fan"] = cpu;
        if (pump != null) map["CPU.Pump"] = pump;
        if (chassis != null) map["CASE.Fan"] = chassis;
    }
}
