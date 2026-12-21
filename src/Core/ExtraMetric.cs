using System.Text.Json.Serialization;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.src.Core;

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

    private string SensorTitle()
    {
        var name = Sensor;
        if (LanguageManager.CurrentLang.StartsWith("zh"))
        {
            name = name.Replace("GPU Hot Spot", "GPU 热点").Replace("GPU Hotspot", "GPU 热点")
                .Replace("GPU Memory Junction", "显存结温").Replace("GPU Memory", "显存")
                .Replace("CPU Core", "CPU 核心").Replace("GPU Core", "GPU 核心")
                .Replace("Read Rate", "读取速度").Replace("Write Rate", "写入速度")
                .Replace("Total Activity", "总活动时间").Replace("Upload Speed", "上传速度").Replace("Download Speed", "下载速度");
        }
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

    public string Format(float value, string? unitOverride)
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
            if (value >= 1024)
            {
                var parts = MetricUtils.FormatDataSizeParts(value);
                number = parts.val;
                unit = parts.unit + (rate ? "/s" : "");
            }
            else number = value.ToString("0.#");
        }
        else number = value.ToString(Kind is "Voltage" or "Current" or "FrameTime" ? "0.###" : "0.##");
        return number + MetricUtils.GetDisplayUnit(Key, unit, unitOverride);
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
