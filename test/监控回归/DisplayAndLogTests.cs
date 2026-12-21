using SlimMonitor;
using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Helpers;
using SlimMonitor.src.UI.Controls;
using System.Text;
using System.Text.Json;

internal static class DisplayAndLogTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run(bool live)
    {
        LanguageManager.Load("zh");
        var left = new Rectangle(-1920, 0, 1920, 1080);
        var right = new Rectangle(0, 0, 2560, 1440);
        var area = left with { Height = 1032 };
        Check(OverlayDock.Snap(new(-1913, 6, 220, 400), area, 10) == new Point(-1920, 0), "negative monitor and corner");
        Check(OverlayDock.Snap(new(-232, 50, 220, 400), area, 10).X == -232 &&
            OverlayDock.Snap(new(-232, 50, 220, 400), area, 15).X == -220, "DPI snap threshold");
        Check(OverlayDock.Target(new(-220, 50, 220, 400), area, [left, right], 10, 5).Edge == DockEdge.None,
            "no hiding onto adjacent screen");
        Check(OverlayDock.Target(new(-1400, 632, 220, 400), area, [left, right], 10, 5).Edge == DockEdge.None,
            "no hiding onto taskbar");
        var target = OverlayDock.Target(new(-1920, 50, 220, 400), area, [left, right], 10, 5);
        Check(target.Edge == DockEdge.Left && target.Hidden.X == -2135, "visible strip");
        var a = new Point(40, 0);
        var b = new Point(40, -260);
        var mid = OverlayDock.Interpolate(a, b, .5);
        Check(mid.Y < 0 && mid.Y > -260 && OverlayDock.Interpolate(a,b,1) == b, "smooth docking endpoints");
        TestStyle(live);
        var dir = Directory.CreateTempSubdirectory("SlimMonitor-CSV-");
        try { TestFiles(dir.FullName); }
        finally { dir.Delete(true); }

    }

    private static void TestFiles(string folder)
    {
        var cfg = new Settings { ShowTaskbar = false };
        cfg.InitDefaultItems();
        foreach (var item in cfg.MonitorItems) item.VisibleInPanel = item.Key is "CPU.Temp" or "DASH.IP";
        cfg.MonitorItems.Single(m => m.Key == "CPU.Temp").UserLabel = "=CPU,\"A\"";
        var log = new MonitorLog();
        var at = DateTimeOffset.Now;
        log.Record(cfg, _ => throw new Exception("unexpected read"), at);
        Check(log.Count == 0 && !cfg.LogEnabled, "logging off");
        cfg.LogEnabled = true;
        log.Record(cfg, k => k == "CPU.Temp" ? 52.125f : throw new Exception(k), at);
        log.Record(cfg, _ => throw new Exception("interval"), at.AddMilliseconds(200));
        Check(log.Count == 1 && log.Snapshot()[0].Values.SequenceEqual(new double[] { 52.125 }), "visible hardware and interval");
        cfg.UseCanvas = true;
        cfg.Canvas.Items = [new() { Key = "GPU.Load" }, new() { Key = "GPU.Load" }];
        cfg.ShowTaskbar = true;
        foreach (var m in cfg.MonitorItems) m.VisibleInTaskbar = m.Key is "GPU.Load" or "CPU.Load";
        log.ResetColumns();
        log.Record(cfg, k => k == "CPU.Load" ? null : 25, at.AddSeconds(2));
        var rows = log.Snapshot();
        Check(rows.Length == 2 && rows[1].Columns.Length == 2 && double.IsNaN(rows[1].Values[0]), "deduplicate, missing sample");
        cfg.LogEnabled = false;
        log.Record(cfg, _ => throw new Exception("stopped"), at.AddMinutes(65));
        Check(log.Count == 2 && Directory.GetFiles(folder).Length == 0 && new MonitorLog().Count == 0, "session only, no auto files");
        string csv = Path.Combine(folder, "a.csv"), text = Path.Combine(folder, "a.log");
        MonitorLog.Export(csv, rows, "Time");
        MonitorLog.Export(text, rows, "Time");
        var output = File.ReadAllLines(csv);
        Check(output.Length == 3 && output[0].Contains("\"'=CPU,\"\"A\"\" (°C)\"") &&
            output[1].EndsWith(",52.125,,") && output[2].EndsWith(",,,25"), "CSV escaping and column changes");
        Check(File.ReadAllLines(text) is [var a,var b] && a.Contains("52.125") && b.Contains("25"), "LOG export");
        cfg.LogEnabled = true;
        log.Record(cfg, _ => 42, at.AddMinutes(61));
        Check(log.Count == 1 && rows.Length == 2, "rolling retention and immutable export");
        cfg.LogSizeMB = 1;
        cfg.LogMinutes = 1440;
        for (int i=0;i<15000;i++) log.Record(cfg, _ => i, at.AddHours(2).AddSeconds(i));
        Check(log.Count < 15000 && log.Snapshot()[^1].Values[0] == 14999, "memory limit keeps newest");
        log.Clear();
        Check(log.Count == 0 && File.Exists(csv) && File.Exists(text), "clear only memory");
    }

    internal static void TestStyle(bool live)
    {
        LanguageManager.Load("zh");
        var right = new Rectangle(0, 0, 2560, 1440);
        Check(AdaptiveAppearance.Select(.9, .1).Light && !AdaptiveAppearance.Select(.08, .2).Light,
            "light and dark backgrounds");
        Check(AdaptiveAppearance.Select(.4, .2).Light && !AdaptiveAppearance.Select(.36, .2).Light,
            "fixed luminance threshold");
        Check(AdaptiveAppearance.Select(.4,.7).Opacity > AdaptiveAppearance.Select(.4,.1).Opacity, "busy background");
        Check(AdaptiveAppearance.TextFactor(right, 1) > AdaptiveAppearance.TextFactor(right, 2), "logical font sizing");
        Check(UIFonts.For("CPU 12.3%").Name == "Manrope" && UIFonts.For("温度").Name == "Microsoft YaHei UI", "private fonts");
        var legacy = JsonSerializer.Deserialize<Settings>("""{"SmartContrast":true,"AutoFontSize":false}""")!;
        Check(legacy.SmartStyle && legacy.DeepClone().SmartStyle, "legacy contrast setting and clone");
        var saved = JsonSerializer.Serialize(legacy);
        Check(saved.Contains("SmartStyle") && !saved.Contains("SmartContrast") && !saved.Contains("AutoFontSize"),
            "single persisted style switch");
        Check(!JsonSerializer.Deserialize<Settings>("""{"SmartStyle":false,"SmartContrast":true}""")!.SmartStyle &&
              !JsonSerializer.Deserialize<Settings>("""{"SmartContrast":true,"SmartStyle":false}""")!.SmartStyle,
            "new setting wins regardless of key order");
        var area = new Rectangle(-1920, 0, 1920, 1080);
        var corner = new Rectangle(-1920, 0, 220, 300);
        int count = 0;
        var edge = AdaptiveAppearance.Measure(corner, area, (x, y) =>
        {
            if (!area.Contains(x, y) || corner.Contains(x, y)) throw new Exception("sample outside work area or inside panel");
            return ++count == 1 ? 0xffffffu : 0u;
        });
        Check(count == 6 && edge is { Mean: 0, Range: 0 }, "screen corner and isolated glare");
        Check(AdaptiveAppearance.Measure(corner, area, (_, _) => uint.MaxValue) == null, "unavailable pixels");
        var split = AdaptiveAppearance.Measure(new Rectangle(-900, 280, 200, 250), area,
            (x, _) => x < -800 ? 0u : 0xffffffu);
        Check(split is { Range: 1 } && AdaptiveAppearance.Select(split.Value.Mean, split.Value.Range).Opacity == .98,
            "mixed desktop needs stronger background");
        Check(AdaptiveAppearance.Select(.4,.38).Opacity == .96 &&
              AdaptiveAppearance.Select(.4,.20).Opacity == .94, "opacity adapts to local variation");
        Check(AdaptiveAppearance.Select(.3, 0).Backdrop && AdaptiveAppearance.Select(.89, .7).Backdrop &&
            !AdaptiveAppearance.Select(.01, .02).Backdrop, "taskbar backing on gray and textured scenes");
        Check(AdaptiveAppearance.TextFactor(new Rectangle(0,0,3840,2088),1.5f) == 1.11f &&
              AdaptiveAppearance.TextFactor(new Rectangle(0,0,1920,1040),1f) == 1.055f &&
              AdaptiveAppearance.TextFactor(new Rectangle(0,0,1366,728),1f) == 1f, "4K, full HD and small display scaling");
        VerifyColors();
        var cfg = new Settings { SmartStyle = true, TaskbarCustomLayout = true, TaskbarFontSize = 15, UIScale = .5 };
        var large = AdaptiveAppearance.Sizing(cfg, new Rectangle(0,0,3840,2088), 1.5f);
        Check(large.Scale > 1 && large.Text > large.Scale && cfg.UIScale == .5, "automatic scale and text ignore manual zoom");
        cfg.UseCanvas = true;
        cfg.Canvas.Width = 1600;
        cfg.Canvas.Height = 1200;
        var fit = AdaptiveAppearance.Sizing(cfg, new Rectangle(0,0,1366,728), 1);
        Check(fit.Scale * cfg.Canvas.Width <= 1366 && fit.Scale * cfg.Canvas.Height <= 728, "large canvas fits small screen");
        using var renderer = new TaskbarRenderer();
        var small = renderer.ReloadStyle(cfg, 1.11f, 22);
        Check(small.Size < 15 && small.Height <= 22 && cfg.TaskbarFontSize == 15, "compact taskbar font fits without changing settings");
        cfg.SmartStyle = false;
        Check(AdaptiveAppearance.Sizing(cfg, right, 1) == (.5f, .5f), "manual zoom restored");
        Check(renderer.ReloadStyle(cfg).Size == 15, "manual taskbar font restored");
        if (live) TestLiveAppearance();
    }

    private static void VerifyColors()
    {
        static double Linear(double channel) => channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        static double Luminance(Color c, double alpha, int behind) =>
            .2126 * Linear((alpha * c.R + (1 - alpha) * behind) / 255) +
            .7152 * Linear((alpha * c.G + (1 - alpha) * behind) / 255) +
            .0722 * Linear((alpha * c.B + (1 - alpha) * behind) / 255);
        double minimum = double.MaxValue, separation = double.MaxValue;
        for (int hue = 0; hue < 360; hue += 15)
        for (int step = 0; step <= 20; step++)
        {
            var style = AdaptiveAppearance.Select(step / 20d, 0);
            var colors = SmartColors.Create(style.Light, hue, style.Tone);
            var label = ThemeManager.ParseColor(colors.TextPrimary);
            var value = ThemeManager.ParseColor(colors.ValueSafe);
            separation = Math.Min(separation, Math.Abs(Luminance(label, 1, 0) - Luminance(value, 1, 0)));
            foreach (var foreground in new[] { colors.TextPrimary, colors.ValueSafe, colors.ValueWarn, colors.ValueCrit, colors.TextGroup })
            foreach (var background in new[] { colors.Background, colors.GroupBackground })
            for (int behind = 0; behind <= 255; behind += 255)
            {
                var a = Luminance(ThemeManager.ParseColor(foreground), style.Opacity, behind);
                var b = Luminance(ThemeManager.ParseColor(background), style.Opacity, behind);
                minimum = Math.Min(minimum, (Math.Max(a,b) + .05) / (Math.Min(a,b) + .05));
            }
        }
        Check(minimum >= 4.5, $"text contrast after compositing {minimum:F2}");
        Check(separation > .04, $"label and reading luminance separation {separation:F3}");
    }

    private static void TestLiveAppearance()
    {
        using var backdrop = new Form {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false, TopMost = true, BackColor = Color.White, Bounds = new Rectangle(58, 58, 320, 220)
        };
        using var panel = new Form {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            TopMost = true, ShowInTaskbar = false, Bounds = new Rectangle(110, 110, 190, 110)
        };
        bool split = false;
        int splitX = panel.Left - backdrop.Left + panel.Width / 2 + 10;
        backdrop.Paint += (_, e) =>
        {
            if (split) e.Graphics.FillRectangle(Brushes.Black, 0, 0, splitX, backdrop.Height);
        };
        static bool WaitFor(Func<bool> ready, int timeout = 5000)
        {
            long end = Environment.TickCount64 + timeout;
            do
            {
                Application.DoEvents();
                if (ready()) return true;
                Thread.Sleep(10);
            } while (Environment.TickCount64 < end);
            return false;
        }
        var cfg = new Settings { Opacity = .68, SmartStyle = true };
        var theme = new Theme();
        using var appearance = new AdaptiveAppearance(panel, cfg);
        panel.Paint += (_, e) => e.Graphics.Clear(ThemeManager.ParseColor(appearance.Resolve(theme).Color.Background));
        backdrop.Show();
        panel.Show(backdrop);
        if (!WaitFor(() => AdaptiveAppearance.Sample(panel.Bounds, backdrop.Bounds)?.Mean > .95, 1000))
        {
            Console.WriteLine("SKIP desktop does not expose the test backdrop");
            return;
        }
        void Expect(bool light, double opacity, string name)
        {
            long start = Environment.TickCount64;
            bool changed = WaitFor(() => appearance.HasPalette &&
                (ThemeManager.ParseColor(appearance.Resolve(theme).Color.Background).GetBrightness() > .5f) == light &&
                Math.Abs(panel.Opacity - opacity) < .01);
            Check(changed, $"{name}, opacity={panel.Opacity:0.00} after {Environment.TickCount64-start} ms");
        }
        Expect(true, .91, "live white");
        var desktop = Color.FromArgb(170, 170, 170);
        backdrop.BackColor = desktop;
        backdrop.Refresh();
        Check(WaitFor(() => AdaptiveAppearance.Sample(panel.Bounds, backdrop.Bounds) is { Mean: > .39 and < .42 }, 1000),
            "mid-tone desktop in former overlap band");
        WaitFor(() => false, 3500);
        (string, string, string) Colors()
        {
            var c = appearance.Resolve(theme).Color;
            return (c.Background, c.TextPrimary, c.ValueSafe);
        }
        var original = Colors();
        backdrop.BackColor = Color.FromArgb(26, 29, 36);
        backdrop.Refresh();
        Expect(false, .91, "dark browser");
        backdrop.BackColor = desktop;
        backdrop.Refresh();
        Expect(true, .91, "desktop after dark browser");
        Check(Colors() == original, "same palette on first return");
        backdrop.BackColor = Color.FromArgb(199, 226, 253);
        backdrop.Refresh();
        WaitFor(() => false, 3400);
        Expect(true, .91, "light blue chat");
        Check(Colors() != original, "same brightness class responds to tint");
        backdrop.BackColor = desktop;
        backdrop.Refresh();
        WaitFor(() => false, 3400);
        Expect(true, .91, "desktop after light blue chat");
        Check(Colors() == original, "same palette on second return");
        backdrop.BackColor = Color.Black;
        backdrop.Refresh();
        Expect(false, .91, "automatic transition to black");
        split = true;
        backdrop.BackColor = Color.White;
        backdrop.Refresh();
        Check(WaitFor(() => AdaptiveAppearance.Sample(panel.Bounds, backdrop.Bounds) is { Mean: > .35 and < .45, Range: > .9 }, 1000),
            "live mixed desktop in former overlap band");
        Expect(true, .98, "mixed background restores light palette and increases opacity");
        splitX = panel.Left - backdrop.Left + panel.Width / 2 - 10;
        backdrop.Refresh();
        WaitFor(() => false, 3200);
        Expect(true, .98, "bright split stays light");
        split = false;
        backdrop.Refresh();
        Expect(true, .91, "automatic return to white");
        cfg.SmartStyle = false;
        appearance.Reset();
        Check(ReferenceEquals(appearance.Resolve(theme),theme) && Math.Abs(panel.Opacity - cfg.Opacity) < .01,
            "manual palette and opacity restored");
        backdrop.BackColor = Color.Black;
        cfg.SmartStyle = true;
        appearance.Reset();
        Expect(false, .91, "hot re-enable on dark background");

        appearance.Pause();
        var bar = new TaskbarBizHelper(panel, cfg, new TaskbarWinHelper(panel));
        // 在受控背景中模拟任务栏边界，不更改 Explorer 的布局和系统主题。
        typeof(TaskbarBizHelper).GetField("_taskbarRect", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(bar, backdrop.Bounds);
        bar.CheckTheme(true);
        Check(WaitFor(() => bar.TooltipOpacity == .91 && !bar.LastIsLightTheme && bar.Background == bar.TransparentKey),
            "dark taskbar and tooltip");
        split = true;
        backdrop.BackColor = Color.White;
        backdrop.Refresh();
        bar.CheckTheme();
        Check(WaitFor(() => bar.LastIsLightTheme && bar.Background != bar.TransparentKey && bar.TooltipOpacity == .98),
            "textured taskbar adds contrast background");
        split = false;
        backdrop.Refresh();
        bar.CheckTheme();
        Check(WaitFor(() => bar.LastIsLightTheme && bar.Background == bar.TransparentKey && bar.TooltipOpacity == .91),
            "plain taskbar removes contrast background");
        bar.CheckTheme();
        cfg.SmartStyle = false;
        cfg.TaskbarCustomStyle = true;
        cfg.TaskbarColorBg = "#112233";
        bar.CheckTheme(true);
        WaitFor(() => false, 250);
        Check(bar.TransparentKey.ToArgb() == Color.FromArgb(17,34,51).ToArgb() &&
            bar.TooltipOpacity == cfg.Opacity && bar.TooltipTheme == ThemeManager.Current,
            "manual taskbar style survives in-flight sampling");
    }
}
