using System.Diagnostics;
using System.Reflection;
using LibreHardwareMonitor.Hardware;
using SlimMonitor;
using SlimMonitor.src.Core;
using SlimMonitor.src.Core.Actions;
using SlimMonitor.src.SystemServices;
using SlimMonitor.src.UI;

internal static class MetricTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    private static void TestCpuTemperature()
    {
        static Dictionary<string, object?> Data(object obj) => ((MetricProxy)obj).Values;
        static ISensor Temperature(string name, float? value)
        {
            var sensor = DispatchProxy.Create<ISensor, MetricProxy>();
            Data(sensor)["Name"] = name;
            Data(sensor)["Value"] = value;
            Data(sensor)["SensorType"] = SensorType.Temperature;
            return sensor;
        }

        var computer = DispatchProxy.Create<IComputer, MetricProxy>();
        var cpu = DispatchProxy.Create<IHardware, MetricProxy>();
        Data(computer)["Hardware"] = new IHardware[] { cpu };
        Data(cpu)["HardwareType"] = HardwareType.Cpu;
        var die = Temperature("Core (Tctl/Tdie)", null);
        var ccd = Temperature("CCD1 (Tdie)", 0);
        Data(cpu)["Sensors"] = new[] { die, ccd, Temperature("CPU VRM", 73),
            Temperature("CPU Core Distance to TjMax", 63), Temperature("CPU SoC", 52) };
        var component = new ComponentProcessor(computer, new SensorMap());
        Check(component.GetCpuTemp() == null, "missing CPU temperature excludes unrelated readings");
        Data(die)["Value"] = 32f;
        Check(component.GetCpuTemp() == 32, "Ryzen Tctl/Tdie becomes available");
        Data(ccd)["Value"] = 41f;
        Check(component.GetCpuTemp() == 32, "prefer Tctl/Tdie over individual CCDs");
        Data(die)["Value"] = float.NaN;
        Check(component.GetCpuTemp() == 41, "CCD fallback");
        Data(ccd)["Value"] = 255f;
        Check(component.GetCpuTemp() == null, "invalid CPU temperature is not cached");
        Data(cpu)["Sensors"] = new[] { Temperature("CPU Package", 39), Temperature("CPU Core #1", 42) };
        Check(component.GetCpuTemp() == 42, "rediscover CPU sensors after loss");
        var metric = new MetricItem { Key = "CPU.Temp", BoundConfig = new MonitorItemConfig { Key = "CPU.Temp" } };
        Check(metric.GetFormattedText(false) == "—" && metric.GetFormattedText(true) == "—", "missing CPU temperature in panel and taskbar");
        metric.Value = metric.DisplayValue = 32;
        Check(metric.GetFormattedText(false).Contains("32") && metric.CachedPercent > 0, "temperature display recovers");
        metric.Value = null;
        Check(metric.GetFormattedText(false) == "—" && metric.CachedPercent == 0, "clear previous temperature and progress");
    }

    internal static void Run(bool live)
    {
        LanguageManager.Load("en");
        var cfg = new Settings();
        cfg.InitDefaultItems();
        var draft = cfg.DeepClone();
        var source = new ExtraMetric("Temperature", "/gpu/1/temperature/7", "GPU #2", "Hot Spot", "/gpu/1");
        var item = source.AddTo(draft.MonitorItems);
        Check(ReferenceEquals(item, source.AddTo(draft.MonitorItems)), "deduplicate identical ID");
        draft.Canvas.Items.Add(new CanvasMetric { Key = source.Key, Bounds = new(0, 0, 200, 44) });
        draft.UseCanvas = true;
        SettingsChanger.Merge(cfg, draft);
        var copy = cfg.DeepClone();
        copy.InternAllStrings();
        Check(copy.MonitorItems.Last().Source == source && copy.Canvas.Items.Last().Key == source.Key &&
            copy.OnPanel(copy.MonitorItems.Last()), "sensor draft, commit and reload");
        Check(new MetricItem { Key = item.Key, BoundConfig = item }.GetFormattedText(false) == "—", "missing sensor");
        Check(source.Format(70, null).EndsWith("°C"), "sensor unit");
        TestCpuTemperature();
        var stream = new FpsCounter.StreamStats();
        for (int i = 0; i <= 320; i++) stream.Record(6.25 * i, false);
        stream.Sample();
        Check(stream.Fps == 160 && stream.Frames == null, "FPS uses event time without frame statistics");
        stream.Record(2006.25, true);
        stream.Record(2006.25, true);
        stream.Record(2001, true);
        Check(stream.Frames?.Read("FrameTime") == 6.25f, "ignore duplicate and out of order frames");
        stream.Record(5000, true);
        stream.Sample();
        Check(stream.Fps == 0 && stream.Frames == null, "silence clears stale samples");
        for (int i = 1; i <= 100; i++) stream.Record(5000 + i * 10, true);
        stream.Sample();
        Check(stream.Fps == 100 && stream.Frames?.Read("Low1") == 100, "FPS and Low1 resume after pause");
        var frames = new FrameWindow();
        for (int i = 0; i < 999; i++) frames.Add(10);
        frames.Add(110);
        Check(frames.Read("Low1") == 50 && Math.Abs(frames.Read("Low01")!.Value - 1000f/110) < .01 &&
            frames.Read("FrameTime") == 110, "mean slowest frames and last interval");
        var probe = new NetworkProbe();
        probe.Record(null);
        for (int i = 0; i < 30; i++) probe.Record(i);
        Check(probe.Loss == 0 && probe.Latency == 29, "rolling loss");
        probe.Record(null);
        Check(probe.Latency == null && probe.Loss is > 3 and < 4, "timeout is not zero");
        Check(ProcessReadings.BusiestEngine(new() { ["pid_1_luid_A_eng_1"] = 32, ["pid_2_luid_A_eng_1"] = 10,
            ["pid_1_luid_A_eng_0"] = 22, ["pid_3_luid_A_eng_1"] = 90 }, [1, 2]) == 42, "GPU groups by engine");
        Check(!HardwareMonitor.ShouldProbeTemperature(true, false, false, false) &&
              HardwareMonitor.ShouldProbeTemperature(true, false, false, true) &&
              HardwareMonitor.ShouldProbeTemperature(true, false, true, false), "retry missing temperature and resume");
        Check(HardwareMonitor.ShouldProbeTemperature(false, true, false, true) &&
            !HardwareMonitor.ShouldProbeTemperature(false, false, true, true), "alert-only temperature cadence");
        var barOnly = new MonitorItemConfig { Key = "GPU.Load", VisibleInPanel = false, VisibleInTaskbar = true };
        var options = new Settings { ShowTaskbar = false, MonitorItems = [barOnly] };
        Check(!options.IsAnyEnabled("GPU"), "disabled taskbar does not request hardware");
        options.ShowTaskbar = true;
        Check(options.IsAnyEnabled("GPU"), "taskbar sampling resumes");
        Check(new NvidiaMetrics.Requests(options) == default, "basic GPU counters");
        barOnly.Key = "GPU.Clock";
        Check(new NvidiaMetrics.Requests(options).Clock, "request GPU clock");
        barOnly.Key = "GPU.Fan";
        Check(new NvidiaMetrics.Requests(options).Fan, "request GPU RPM");
        var fake = new Dictionary<string, float>();
        foreach (var type in new[] { HardwareType.GpuNvidia, HardwareType.Storage, HardwareType.Network })
        {
            for (int index = 0; index < 2; index++)
            {
                var hw = DispatchProxy.Create<IHardware, MetricProxy>();
                var values = ((MetricProxy)(object)hw).Values;
                values["Name"] = "identical";
                values["HardwareType"] = type;
                values["Identifier"] = new Identifier(type.ToString(), index.ToString());
                values["SubHardware"] = Array.Empty<IHardware>();
                var sensors = new List<ISensor>();
                foreach (string namePart in new[] { "Bus", "Memory" })
                {
                    var sensor = DispatchProxy.Create<ISensor, MetricProxy>();
                    var data = ((MetricProxy)(object)sensor).Values;
                    data["Name"] = namePart;
                    data["Identifier"] = new Identifier(type.ToString(), index.ToString(), "load", "3");
                    data["SensorType"] = SensorType.Load;
                    data["Value"] = index + (namePart == "Bus" ? 40f : 50f);
                    sensors.Add(sensor);
                }
                values["Sensors"] = sensors.ToArray();
                var chosen = ExtraMetric.Sensors(hw).ToArray();
                HardwareMonitor.ReadSelected(hw, chosen, fake);
                Check(fake[chosen[0].Key] == index + 40 && fake[chosen[1].Key] == index + 50, $"isolated {type} #{index}");
            }
        }
        Check(fake.Count == 12, "same-name hardware, shared sensor IDs");
        var buckets = new TrafficBuckets();
        buckets.Track([2, 4]);
        buckets.Add(2, 4096, 2048);
        buckets.Add(4, 0, 2048);
        buckets.Add(5, 12345, 12345);
        Check(buckets.Read([2, 4], 2000) == (2048, 2048), "selected PID network rates");
        Check(buckets.Read([2, 4], 2000) == (0, 0), "network counters reset");
        buckets.Track([]);
        Check(buckets.Read([2, 4], 1000) == null, "retire exited PIDs");
        if (!live) return;

        using (var counters = new SlimMonitor.src.SystemServices.PerformanceCounterManager())
        {
            var config = new Settings { UseWinPerCounters = true, IgnoreSmbTraffic = false };
            config.InitDefaultItems();
            config.MonitorItems.Single(m => m.Key == "DISK.Read").VisibleInPanel = true;
            counters.Update(config);
            Check(!counters.DiskReady && counters.GetDiskRead() == null, "disk requires second sample");
            Thread.Sleep(1100);
            counters.Update(config);
            Check(counters.GetMemoryData().Load is >= 0 and <= 100 && counters.TotalMemoryGB > 0, "native memory");
            Check(counters.GetCpuLoad() is >= 0 and <= 100, "PDH CPU");
            Check(counters.GetDiskRead() >= 0 && counters.GetDiskWrite() >= 0, "PDH disk rates");
            config.UseWinPerCounters = false;
            counters.Update(config);
            Check(counters.GetCpuLoad() == null && counters.GetDiskRead() == null, "release inactive query");
        }
        var memory = new Dictionary<string, double>();
        SystemReadings.Memory(memory);
        Check(memory["Available"] > 0 && memory["Commit"] > 0 && memory["Limit"] >= memory["Commit"], "Windows memory");
        var slow = SystemReadings.Slow(true, true, true);
        Console.WriteLine($"pagefile={slow.ContainsKey("PageUsed")} battery={slow.ContainsKey("BatteryHealth")} physical disks={slow.Keys.Count(k => k.StartsWith("Health/"))}");
        using var process = Process.GetCurrentProcess();
        var name = process.ProcessName;
        ExtraMetric[] selected = [new("Free","C:"), new("Used","C:"), new("Active","C:"),
            new("Connections"), new("ProcessCpu", name), new("ProcessRam", name), new("ProcessGpu", name),
            new("Latency","127.0.0.1"), new("Loss","127.0.0.1"), new("ReadRate","C:"), new("WriteRate","C:")];
        using var monitor = new ExtendedMonitor();
        for (int i = 0; i < 5; i++)
        {
            monitor.Refresh(selected);
            Thread.Sleep(1100);
        }
        foreach (var m in selected) Console.WriteLine($"{m.Kind}={monitor.Get(m.Key)}");
        Check(monitor.Get(selected[0].Key) > 0 && monitor.Get(selected[1].Key) is >= 0 and <= 100, "Windows drive");
        Check(monitor.Get(selected[2].Key) is >= 0 and <= 100 && monitor.Get(selected[9].Key) >= 0 &&
            monitor.Get(selected[10].Key) >= 0, "volume activity, read and write");
        Check(monitor.Get(selected[4].Key) is >= 0 and <= 100 && monitor.Get(selected[5].Key) > 0, "process CPU and working set");
        Check(monitor.Get(selected[7].Key) >= 0 && monitor.Get(selected[8].Key) == 0, "ICMP loopback");
        Check(monitor.Get(selected[3].Key) >= 0, "TCP snapshot");

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
        {
            using var net = new ProcessTraffic();
            net.Buckets.Track([Environment.ProcessId]);
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            using var client = new System.Net.Sockets.TcpClient();
            client.Connect((System.Net.IPEndPoint)listener.LocalEndpoint);
            using var peer = listener.AcceptTcpClient();
            var buffer = new byte[8192];
            client.GetStream().Write(buffer);
            peer.GetStream().ReadExactly(buffer);
            Thread.Sleep(2000);
            Check(net.Buckets.Read([Environment.ProcessId], 2000)?.Up > 0, "live ETW send");
        }
        else Console.WriteLine("SKIP live ETW: requires elevated Windows session");

        var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsNetworkEnabled = true,
            IsMemoryEnabled = true, IsStorageEnabled = true, IsBatteryEnabled = true };
        try
        {
            computer.Open();
            var snapshot = new Dictionary<string, float>();
            foreach (var hw in computer.Hardware)
            {
                hw.Update();
                var sensors = ExtraMetric.Sensors(hw).ToArray();
                foreach (var same in sensors.GroupBy(m => m.Target).Where(g => g.Count() > 1))
                    Console.WriteLine("shared id: " + string.Join(", ", same.Select(m => m.Sensor)));
                Check(sensors.Select(m => m.Key).Distinct().Count() == sensors.Length, "unique sensor keys");
                if (hw.HardwareType is HardwareType.Cpu or HardwareType.GpuNvidia or HardwareType.Storage)
                    Console.WriteLine(string.Join(", ", sensors.Select(m => m.Sensor).Where(n => !n.Any(char.IsDigit)).Take(28)));
                HardwareMonitor.ReadSelected(hw, sensors, snapshot);
                Console.WriteLine($"{hw.HardwareType} sensors={sensors.Length} values={sensors.Count(s=>snapshot.ContainsKey(s.Key))}");
            }
            Check(snapshot.Count > 0, "Windows sensor enumeration and values");
        }
        finally { computer.Close(); }
    }
}


public class MetricProxy : DispatchProxy
{
    public Dictionary<string, object?> Values { get; } = new();
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method!.Name.StartsWith("get_") ? Values.GetValueOrDefault(method.Name[4..]) : null;
}
