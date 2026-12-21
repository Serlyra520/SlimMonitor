namespace SlimMonitor.Core;

// 每个指标独立确认峰值。自动上限和手动上限分开保存，切回自动时可继续使用学习结果。
internal sealed class HardwareCalibration
{
    internal sealed record Rule(string Key, string Unit, int Ceiling, int Step,
        Func<Settings, float> Learned, Action<Settings, float> Set)
    {
        // 自动校准过滤孤立的高读数。高功率设备和高速工业扇可手动扩展量程。
        internal int ManualCeiling => Unit switch { "RPM" => 100000, "W" => 10000, _ => 20000 };
    }

    internal static readonly Rule[] Rules =
    [
        new("CPU.Power", "W", 600, 1, s => s.RecordedMaxCpuPower, (s,v) => s.RecordedMaxCpuPower = v),
        new("CPU.Clock", "MHz", 10000, 25, s => s.RecordedMaxCpuClock, (s,v) => s.RecordedMaxCpuClock = v),
        new("GPU.Power", "W", 1200, 1, s => s.RecordedMaxGpuPower, (s,v) => s.RecordedMaxGpuPower = v),
        new("GPU.Clock", "MHz", 6000, 25, s => s.RecordedMaxGpuClock, (s,v) => s.RecordedMaxGpuClock = v),
        new("CPU.Fan", "RPM", 10000, 50, s => s.RecordedMaxCpuFan, (s,v) => s.RecordedMaxCpuFan = v),
        new("CPU.Pump", "RPM", 10000, 50, s => s.RecordedMaxCpuPump, (s,v) => s.RecordedMaxCpuPump = v),
        new("GPU.Fan", "RPM", 10000, 50, s => s.RecordedMaxGpuFan, (s,v) => s.RecordedMaxGpuFan = v),
        new("CASE.Fan", "RPM", 10000, 50, s => s.RecordedMaxChassisFan, (s,v) => s.RecordedMaxChassisFan = v)
    ];

    private static readonly Dictionary<string, Rule> ByKey = Rules.ToDictionary(r => r.Key);
    private readonly Dictionary<string, (long Time, int Count, float Minimum)> _peaks = new();

    internal static float Ceiling(string key, Settings? settings = null)
    {
        var rule = ByKey[key];
        return settings != null && settings.ManualLimits.TryGetValue(key, out float value) &&
            value > rule.Ceiling && value <= rule.ManualCeiling ? value : rule.Ceiling;
    }

    internal static bool Supports(string key) => ByKey.ContainsKey(key);

    internal static float Limit(Settings settings, string key)
    {
        if (settings.ManualLimits.TryGetValue(key, out float limit) && float.IsFinite(limit) && limit > 0)
            return limit;
        return key switch
        {
            "CPU.Voltage" => 1.6f, "BAT.Power" => 100f, "BAT.Voltage" => 20f, "BAT.Current" => 5f,
            _ => ByKey.TryGetValue(key, out var rule) ? rule.Learned(settings) : 1
        };
    }

    internal static void Normalize(Settings settings)
    {
        settings.ManualLimits ??= new();
        Settings? defaults = null;
        foreach (var rule in Rules)
        {
            if (settings.ManualLimits.TryGetValue(rule.Key, out float manual) && (!float.IsFinite(manual) || manual < 1 || manual > rule.ManualCeiling))
                settings.ManualLimits.Remove(rule.Key);
            var value = rule.Learned(settings);
            if (!float.IsFinite(value) || value <= 0 || value > rule.Ceiling)
                rule.Set(settings, rule.Learned(defaults ??= new Settings()));
        }
    }

    internal void Reset() => _peaks.Clear();

    internal bool Update(Settings settings, Dictionary<string, float> fresh, long now)
    {
        bool changed = false;
        foreach (var rule in Rules)
        {
            var key = rule.Key;
            if (!fresh.TryGetValue(key, out var value) || !float.IsFinite(value) || value <= 0 ||
                value > rule.Ceiling || value <= rule.Learned(settings) || settings.ManualLimits.ContainsKey(key))
            {
                _peaks.Remove(key);
                continue;
            }

            // 风扇和水泵可能来自三秒一次的主板扫描。同一读数不能因界面高刷而反复计数。
            int interval = rule.Unit == "RPM" ? 3000 : 1000;
            if (!_peaks.TryGetValue(key, out var peak) || now - peak.Time > 6000)
            {
                _peaks[key] = (now, 1, value);
                continue;
            }
            if (now - peak.Time < interval) continue;
            float confirmed = Math.Min(peak.Minimum, value);
            if (peak.Count < 2)
            {
                _peaks[key] = (now, peak.Count + 1, confirmed);
                continue;
            }

            // 三次独立采样都达到的水平才参与校准，预留 2% 避免小幅波动频繁写盘。
            float limit = MathF.Ceiling(confirmed * 1.02f / rule.Step) * rule.Step;
            rule.Set(settings, Math.Min(rule.Ceiling, limit));
            _peaks.Remove(key);
            changed = true;
        }
        settings.MaxRecordsChanged |= changed;
        return changed;
    }
}
