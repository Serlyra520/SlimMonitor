using System.Globalization;
using System.Reflection;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using SlimMonitor;
using SlimMonitor.Core;
using SlimMonitor.SystemServices;
using SlimMonitor.UI.Controls;
using SlimMonitor.UI.Helpers;
using SlimMonitor.ThemeEditor;

internal static class AuditTests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    static T Proxy<T>(params (string Name, object Value)[] values) where T : class
    {
        var instance = DispatchProxy.Create<T, MetricProxy>();
        foreach (var (key, value) in values) ((MetricProxy)(object)instance).Values[key] = value;
        return instance;
    }

    internal static void Run()
    {
        LanguageManager.Load("zh");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var cfg = Settings.Load();
        Check(HardwareValueProvider.VramCapacity(8192) == 8 && HardwareValueProvider.VramCapacity(8f * 1073741824) == 8, "VRAM units");
        Check(HardwareRules.IsIntegratedRadeon("AMD Radeon 780M Graphics") && !HardwareRules.IsIntegratedRadeon("Radeon RX 7800 XT"), "Radeon classes");
        Check(!HardwareRules.IsDiscreteArc("Intel Arc 140V") && HardwareRules.IsDiscreteArc("Intel Arc B580"), "Arc token boundaries");
        Check(HardwareRules.IsDiscreteArc("Intel ArcC770") && !HardwareRules.IsDiscreteArc("Intel Arc UHD"), "Arc compact model");
        Check(new ExtraMetric("ProcessUp").Format(-2048, null).EndsWith("KB/s", StringComparison.Ordinal), "signed byte rate");
        Check(MetricUtils.GetType("CUSTOM.SYSTEM.LOAD") == MetricType.Unknown, "exact built-in keys");
        string suffix = Guid.NewGuid().ToString("N");
        Check(TraceSessions.TryOwner("SlimMonitor-FPS-456-" + suffix, out int owner) && owner == 456 &&
            !TraceSessions.TryOwner("SlimMonitor-Net-" + suffix, out _) &&
            !TraceSessions.TryOwner("Other-FPS-456-" + suffix, out _), "ETW ownership");
        var strip = new Rectangle(-1000, 10, 1000, 48);
        Check(TaskbarSpace.Fit([new Rectangle(-650, 10, 440, 48)], strip, -100, -450, 300, 4)
            == new Rectangle(-954, 10, 300, 48), "avoid centered buttons on secondary display");
        Check(TaskbarSpace.Fit([strip], strip, -100, -450, 300, 4).IsEmpty, "no taskbar space");
        using (var host = new Form())
        {
            new TaskbarWinHelper(host).ApplyLayeredStyle(Color.Fuchsia, true);
            Check(!host.IsHandleCreated, "layering waits for handle");
        }
        var cpuDevice = Proxy<IHardware>(("HardwareType", HardwareType.Cpu));
        var gpuDevice = Proxy<IHardware>(("HardwareType", HardwareType.GpuAmd));
        ISensor Reading(SensorType type, string name) => Proxy<ISensor>(("SensorType", type), ("Name", name));
        Check(SensorMatcher.Match(cpuDevice, Reading(SensorType.Voltage, "CPU Core VID")) == null &&
            SensorMatcher.Match(cpuDevice, Reading(SensorType.Voltage, "CPU Vcore")) == "CPU.Voltage", "exclude requested voltages");
        Check(SensorMatcher.Match(gpuDevice, Reading(SensorType.Temperature, "GPU VR Core")) == null &&
            SensorMatcher.Match(gpuDevice, Reading(SensorType.Temperature, "GPU Core")) == "GPU.Temp", "exclude GPU regulator temperature");
        var board = Proxy<IHardware>(("HardwareType", HardwareType.Motherboard), ("Name", "Board [A]"));
        var io = Proxy<IHardware>(("HardwareType", HardwareType.SuperIO), ("Name", "Chip"));
        var pc = Proxy<IComputer>(("Hardware", new[] { board, io }));
        ISensor Sensor(string name, int n, float value = 0) => Proxy<ISensor>(
            ("Name", name), ("Hardware", io), ("Identifier", new Identifier("fan", n.ToString())), ("Value", value));
        var fan = Sensor("Auto [CPU]", 2);
        var duplicate = Sensor("Auto [CPU]", 3);
        Check(HardwareScanner.Resolve([fan], pc, "Auto [CPU] [Board [A]]") == fan, "SuperIO and brackets");
        Check(HardwareScanner.Resolve([fan], pc, "[Chip] Auto [CPU]") == fan, "legacy fan format");
        Check(HardwareScanner.Resolve([fan, duplicate], pc, "Auto [CPU]") == null &&
            HardwareScanner.Resolve([fan, duplicate], pc, HardwareScanner.SensorId(duplicate)) == duplicate, "reject ambiguous sensor labels");
        Check(NetworkManager.Direction("Data Uploaded") == "NET.Up", "network sensor fallback");
        Check(NetworkManager.Direction("Setup") == null && NetworkManager.Direction("backup") == null &&
            NetworkManager.Direction("Upload Speed") == "NET.Up" && NetworkManager.Direction("rx") == "NET.Down", "network term boundaries");
        Check(NetworkProbe.ValidTarget("example.com") && !NetworkProbe.ValidTarget("http://example.com") &&
            !NetworkProbe.ValidTarget("0.0.0.0"), "probe target validation");
        Check(SystemReadings.Capacity((ushort)6030) == 6030 && SystemReadings.Capacity(853uL) == 853 &&
            SystemReadings.Capacity(-1) == null, "battery field widths");
        Check(BatteryService.GetBatteryValue("BAT.Power", new() { ["BAT.Power"] = Sensor("Discharge Rate", 4, 25.4f) }) == -25.4f, "negative discharge");
        Check(MetricUtils.GetValueStr("BAT.Power", -25.4f) == "-25.4" && MetricUtils.GetValueStr("BAT.Current", -101f) == "-101", "symmetric precision");
        Check(MetricUtils.GetProgressValue("NET.Up", 500) < .01 && MetricUtils.GetProgressValue("NET.Up", 0) == 0, "network progress scale");
        cfg.DetectedGpuVramTotalGB = 8;
        var metric = new MetricItem(cfg) { Key = "GPU.VRAM", BoundConfig = new() { Key = "GPU.VRAM" }, Value = 42.5f, DisplayValue = 42.5f };
        Check(metric.GetFormattedText(false, "{U}%") == "42.5%" && metric.GetFormattedText(false, "{u}").EndsWith("GB"), "capacity templates");
        metric.Value = null;
        Check(metric.GetFormattedText(false, "MB", true) == "—" && metric.CachedPercent == 0 && metric.CachedColorState == 0, "canvas clears stale values");
        Check(ExtraMetric.KindFrom("EXT").IsEmpty && ExtraMetric.KindFrom("CPU.Load").IsEmpty, "invalid extensions");
        byte[] table = new byte[4 + 2 * 56];
        BitConverter.GetBytes(2).CopyTo(table, 0);
        BitConverter.GetBytes(5).CopyTo(table, 4 + 48);
        Check(SystemReadings.Established(table, true) == 1, "IPv6 TCP established states");
        BitConverter.GetBytes(5).CopyTo(table, 4);
        Check(SystemReadings.Established(table, false) == 1, "IPv4 TCP established states");
        Check(NetworkProbe.ValidTarget("127.0.0.1") && !NetworkProbe.ValidTarget("::"), "single-host probe");
        var source = new Settings();
        source.InitDefaultItems();
        var copy = source.DeepClone();
        copy.Thresholds.Battery.Warn = 30;
        copy.MonitorItems[0].UserLabel = "changed";
        copy.DefaultCanvas.Items.Clear();
        Check(source.MonitorItems[0].UserLabel != "changed" && source.Thresholds.Battery.Warn == 60 && source.Canvas.Items.Count > 0,
            "draft collections and thresholds are independent");
        var layer = new CanvasMetric { Key = "CPU.Load" };
        layer.Place(new Rectangle(2,3,130,100), new CanvasLayout { Width=23, Height=12 });
        Check(layer.Bounds == new Rectangle(0,0,23,12), "tiny canvas");
        var bounds = new Rectangle(-1920,0,1920,1080);
        Check(TaskbarWinHelper.ResolveBounds(new(-1920,0,1920,55),bounds,new(-1920,36,1920,1044)) == new Rectangle(-1920,0,1920,36), "top taskbar");
        Check(TaskbarWinHelper.ResolveBounds(new(-60,0,60,1080),bounds,new(-1920,0,1880,1080)) == new Rectangle(-40,0,40,1080), "right taskbar");
        Check(TaskbarWinHelper.ResolveBounds(new(-1920,0,65,1080),bounds,new(-1880,0,1880,1080)) == new Rectangle(-1920,0,40,1080), "left taskbar");
        Check(TrafficHistoryForm.GetKey(new DateTime(2024,12,31), HistoryViewMode.Weekly) ==
            TrafficHistoryForm.GetKey(new DateTime(2025,1,1), HistoryViewMode.Weekly), "ISO year boundary");
        var options = JsonSerializer.Deserialize<Settings>("""{"AlertTempThreshold":-2,"Opacity":0,"UIScale":-1,"RefreshMs":0,"TaskbarInnerSpacing":-50,"CanvasPresets":null,"Thresholds":{"Temp":{"Warn":90,"Crit":50}}}""")!;
        Check(options.CanvasPresets != null && options.AlertTempThreshold > 20 && options.Opacity >= .1 && options.UIScale > 0 &&
            options.RefreshMs >= 100 && options.TaskbarInnerSpacing >= 0 && options.Thresholds.Temp.Crit >= 90, "configuration bounds");
        Check(new[] { "青瓷", "LPT1", "COM2.txt", "..", "../name", "NUL", "AUX", "bad." }.All(n => !ThemeFileService.IsValidName(n))
            && ThemeFileService.IsValidName("My Theme"), "theme path guard");
        Check(ThemeManager.ParseColor("#88ABCDEF").ToArgb() == unchecked((int)0x88ABCDEF), "span color parsing");
        var theme = ThemeManager.ReadPreset("青瓷");
        theme.Font.Item = -1;
        theme.Scale(0, 0);
        theme.DisposeFonts();
        theme.DisposeFonts();
        Check(theme.FontItem.Height > 0, "font reset");
        Check(SlimNumberInput.TryNumber("1,25", out double number) && number == 1.25 && !SlimNumberInput.TryNumber("1,2.4", out _), "localized numbers");
        string path = @"C:\" + new string('a',280);
        Check(SlimMonitor.Program.MutexName(path) == SlimMonitor.Program.MutexName(path.ToLowerInvariant()) &&
            SlimMonitor.Program.MutexName(path) != SlimMonitor.Program.MutexName(path + "b"), "stable path mutex");
        var log = new MonitorLog();
        cfg.LogEnabled = true;
        var at = DateTimeOffset.Now;
        foreach (var m in cfg.MonitorItems) m.VisibleInPanel = m.Key == "DATA.DayDown";
        double exact = 10737418241d;
        log.Record(cfg, _ => exact, at);
        foreach (var m in cfg.MonitorItems) m.VisibleInPanel = m.Key == "GPU.Power";
        log.ResetColumns();
        log.Record(cfg, _ => 55, at.AddSeconds(1));
        Check(log.Latest("DATA.DayDown") > 0 && log.LoggedColumns.Count() == 2, "historical metric latest reading");
        var dir = Directory.CreateTempSubdirectory("SlimAudit-");
        try
        {
            var file = Path.Combine(dir.FullName, "metrics.csv");
            File.WriteAllText(file, "original");
            MonitorLog.Export(file, log.Snapshot(), "  =formula");
            Check(File.ReadAllText(file).Contains("10737418241") && File.ReadAllText(file).StartsWith("\"'  =formula"), "exact byte count and quoted header");
            using var held = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            try { MonitorLog.Export(file, log.Snapshot(), "bad"); throw new InvalidOperationException("locked file replaced"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Check(Directory.GetFiles(dir.FullName).Length == 1 && File.ReadAllText(file).Contains("10737418241"), "failed export preserves target");
        }
        finally { dir.Delete(true); }
    }
}
