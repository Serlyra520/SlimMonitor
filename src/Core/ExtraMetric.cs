using System.Text.Json.Serialization;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.Core;

namespace SlimMonitor;

// 设备标识用于绑定数据源，显示名称可修改，也允许多块设备同名。
public sealed record ExtraMetric(string Kind, string Target = "", string Device = "", string Sensor = "", string Root = "")
{
    [JsonIgnore] public string Key => IsSensor
        ? $"EXT.{Kind}/{Root}|{Target}|{Sensor}"
        : $"EXT.{Kind}/{Target}";
    [JsonIgnore] public bool IsSensor => Root.Length > 0;
    [JsonIgnore] public bool IsProcess => Kind.StartsWith("Process", StringComparison.Ordinal);
    [JsonIgnore] public string Title => IsSensor ? SensorTitle() : LanguageManager.T("Extra." + Kind);
    [JsonIgnore] public string ShortLabel => IsSensor ? Label : Device.Length == 0 ? Title : $"{Device} {Title}";

    private static readonly (string Original, string Key)[] SensorNames =
    [
        ("GPU Hot Spot", "Sensors.GPUHotSpot"),
        ("GPU Hotspot", "Sensors.GPUHotspot"),
        ("GPU Memory Junction", "Sensors.GPUMemoryJunction"),
        ("GPU Memory", "Sensors.GPUMemory"),
        ("CPU Core", "Sensors.CPUCore"),
        ("GPU Core", "Sensors.GPUCore"),
        ("Read Rate", "Sensors.ReadRate"),
        ("Write Rate", "Sensors.WriteRate"),
        ("Total Activity", "Sensors.TotalActivity"),
        ("Upload Speed", "Sensors.UploadSpeed"),
        ("Download Speed", "Sensors.DownloadSpeed"),
    ];

    private string SensorTitle()
    {
        var name = Sensor;
        foreach (var (original, key) in SensorNames)
            if (name.Contains(original, StringComparison.Ordinal))
                name = name.Replace(original, LanguageManager.T(key), StringComparison.Ordinal);
        var type = Kind switch
        {
            "Clock" or "Load" or "Temperature" or "Power" or "Voltage" or "Control" => LanguageManager.T("Extra." + Kind),
            _ => ""
        };
        return type.Length == 0 || name.Contains(type, StringComparison.OrdinalIgnoreCase) ? name : $"{name} {type}";
    }

    [JsonIgnore] public string Label
    {
        get
        {
            if (!IsSensor) return Device.Length == 0 ? Title : $"{Device}  {Title}";
            string suffix = Root[(Root.LastIndexOf('/') + 1)..];
            return int.TryParse(suffix, out int index) ? $"#{index}  {Title}" : $"{Title}  {Device}";
        }
    }
    [JsonIgnore] public string Unit => UnitOf(Kind);

    public static string UnitOf(ReadOnlySpan<char> kind) => kind switch
    {
        "Temperature" => "°C", "Voltage" => "V", "Current" => "A", "Power" => "W",
        "Clock" => "MHz", "Frequency" => "Hz", "Fan" => " RPM", "Flow" => " L/h",
        "Load" or "Level" or "Control" or "Humidity" or "BatteryHealth" or "Used" or "Active"
            or "ProcessCpu" or "ProcessGpu" or "Loss" or "CommitLoad" => "%",
        "TimeSpan" => " s", "Timing" => " ns", "Noise" => " dBA", "Conductivity" => " µS/cm",
        "Energy" => " mWh", "Data" => " GB", "SmallData" => " MB",
        "Throughput" or "ReadRate" or "WriteRate" or "ProcessUp" or "ProcessDown" => "B/s",
        "Available" or "Commit" or "Limit" or "PageUsed" or "PageSize" or "Free" or "ProcessRam" => "B",
        "Runtime" => " min", "Low1" or "Low01" => " FPS", "FrameTime" or "Latency" => " ms",
        _ => ""
    };

    public static ReadOnlySpan<char> KindFrom(string key)
    {
        if (string.IsNullOrEmpty(key) || !key.StartsWith("EXT.", StringComparison.Ordinal)) return default;
        var text = key.AsSpan(4);
        int end = text.IndexOf('/');
        return end < 0 ? text : text[..end];
    }

    public string Format(float value, string? unitOverride, bool hideUnit = false)
    {
        if (Kind == "Health") return LanguageManager.T("Extra." + (value switch
        {
            0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Unknown"
        }));
        string unit = Unit;
        string number;
        if (unit is "B" or "B/s")
        {
            bool rate = unit == "B/s";
            if (Math.Abs(value) >= 1024)
            {
                var parts = MetricUtils.FormatDataSizeParts(value);
                number = parts.val;
                unit = parts.unit + (rate ? "/s" : "");
            }
            else number = value.ToString("0.#");
        }
        else number = value.ToString(Kind is "Voltage" or "Current" or "FrameTime" ? "0.###" : "0.##");
        return hideUnit ? number : number + MetricUtils.GetDisplayUnit(Key, unit, unitOverride);
    }

    public MonitorItemConfig AddTo(List<MonitorItemConfig> items)
    {
        var item = items.Find(m => m.Key == Key);
        if (item != null) return item;
        item = new MonitorItemConfig
        {
            Source = this, Key = Key, VisibleInPanel = false, VisibleInTaskbar = false,
            SortIndex = items.Count == 0 ? 1 : items.Max(m => m.SortIndex) + 1,
            TaskbarSortIndex = items.Count == 0 ? 1 : items.Max(m => m.TaskbarSortIndex) + 1
        };
        items.Add(item);
        return item;
    }

    internal static IEnumerable<(IHardware Hardware, ISensor Sensor)> Enumerate(IHardware hw)
    {
        foreach (var sensor in hw.Sensors) yield return (hw, sensor);
        foreach (var sub in hw.SubHardware)
            foreach (var pair in Enumerate(sub)) yield return pair;
    }

    internal static IEnumerable<ExtraMetric> Sensors(IHardware root)
    {
        foreach (var (owner, s) in Enumerate(root))
            yield return new ExtraMetric(s.SensorType.ToString(), s.Identifier.ToString(),
                owner.Name, s.Name, root.Identifier.ToString());
    }
}
