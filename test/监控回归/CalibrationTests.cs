using SlimMonitor;
using SlimMonitor.Core;
using SlimMonitor.Core.Actions;

internal static class CalibrationTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        var cfg = new Settings();
        var cal = new HardwareCalibration();
        bool Power(float value, long ms) => cal.Update(cfg, new() { ["CPU.Power"] = value }, ms);
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, -5f, 0f, 601f })
            for (int i = 0; i < 3; i++) Power(invalid, i * 1000);
        Check(cfg.RecordedMaxCpuPower == 65 && !cfg.MaxRecordsChanged, "invalid values ignored");
        Power(520, 3000);
        Power(35, 4000);
        Power(500, 5000);
        Check(cfg.RecordedMaxCpuPower == 65, "isolated power spikes ignored");
        Power(48, 6000);
        for (int i = 0; i < 10; i++) Power(100, 7000 + i * 100);
        Check(cfg.RecordedMaxCpuPower == 65, "fast refresh cannot confirm a peak in one second");
        Power(570, 8000);
        Check(Power(99, 9000) && cfg.RecordedMaxCpuPower == 101 && cfg.MaxRecordsChanged,
            "sustained power and a spurious maximum");
        Check(!Power(50, 10000) && cfg.RecordedMaxCpuPower == 101, "idle reading does not shrink range");
        Power(200, 11000);
        Power(200, 12000);
        Power(200, 30000);
        Check(cfg.RecordedMaxCpuPower == 101, "sleep breaks confirmation");
        cal.Update(cfg, new(), 31000);
        Power(180, 32000);
        Power(180, 33000);
        Check(cfg.RecordedMaxCpuPower == 101, "missing readings break confirmation");
        var draft = cfg.DeepClone();
        Power(181, 34000);
        var learned = cfg.RecordedMaxCpuPower;
        draft.ManualLimits["CPU.Power"] = 88;
        SettingsChanger.Merge(cfg, draft);
        draft.ManualLimits.Clear();
        Check(learned > 180 && cfg.RecordedMaxCpuPower == learned && HardwareCalibration.Limit(cfg, "CPU.Power") == 88,
            "apply keeps new live peak and copies manual override");
        for (int i = 0; i < 4; i++) Power(260, 35000 + i * 1000);
        Check(cfg.RecordedMaxCpuPower == learned && HardwareCalibration.Limit(cfg.DeepClone(), "CPU.Power") == 88,
            "manual cap persists and stays fixed");
        SettingsChanger.Merge(cfg, draft);
        Check(HardwareCalibration.Limit(cfg, "CPU.Power") == learned, "clear restores learned limit");

        cfg = new Settings();
        var readings = HardwareCalibration.Rules.ToDictionary(r => r.Key, r => 1.2f * r.Learned(cfg));
        for (int i = 0; i < 6; i++) cal.Update(cfg, readings, 40000 + i * 1000);
        Check(cfg.RecordedMaxCpuClock > 5000 && cfg.RecordedMaxGpuPower > 110 && cfg.RecordedMaxCpuFan == 4000,
            "independent frequency, power and fan cadence");
        cal.Update(cfg, readings, 46000);
        foreach (var rule in HardwareCalibration.Rules)
            Check(rule.Learned(cfg) >= readings[rule.Key] && rule.Learned(cfg) <= rule.Ceiling, rule.Key + " learned");
        cfg.ManualLimits["CPU.Power"] = 900;
        cfg.ManualLimits["CPU.Fan"] = 24000;
        HardwareCalibration.Normalize(cfg);
        Check(HardwareCalibration.Ceiling("CPU.Power", cfg) == 900 && HardwareCalibration.Limit(cfg,"CPU.Fan") == 24000 &&
            HardwareCalibration.Ceiling("CPU.Power") == 600, "manual high power and industrial fan ranges");
        cfg.RecordedMaxCpuClock = 0;
        cfg.RecordedMaxGpuPower = 5000;
        cfg.ManualLimits["CPU.Fan"] = -1;
        HardwareCalibration.Normalize(cfg);
        Check(cfg.RecordedMaxCpuClock == 4200 && cfg.RecordedMaxGpuPower == 100 && !cfg.ManualLimits.ContainsKey("CPU.Fan"),
            "invalid legacy limits recovered");
    }
}
