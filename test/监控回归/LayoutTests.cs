using System.Text.Json;
using SlimMonitor;
using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Helpers;

internal static class LayoutTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        LanguageManager.Load("zh");
        foreach (bool horizontal in new[] { true, false })
        foreach (bool free in new[] { true, false })
        {
            var json = JsonSerializer.Serialize(new { HorizontalMode = horizontal, UseCanvas = free, HorizontalSingleLine = true });
            var cfg = JsonSerializer.Deserialize<Settings>(json)!.DeepClone();
            Check(cfg.HorizontalMode == horizontal && cfg.CanvasActive == (!horizontal && free) && cfg.HorizontalSingleLine,
                $"legacy horizontal={horizontal}, canvas={free}");
        }

        var seen = new HashSet<string>();
        foreach (var tint in new[] { Color.Gray, Color.SkyBlue, Color.Orange, Color.Orchid })
        foreach (double light in new[] { .12, .78 })
        {
            var selection = AdaptiveAppearance.Select(light, .1, tint);
            var source = ThemeManager.ReadPreset(ThemeManager.DefaultName);
            var view = AdaptiveAppearance.Palette(source, selection);
            Check(ReferenceEquals(view.Layout, source.Layout) && ReferenceEquals(view.Font, source.Font)
                && seen.Add(view.Color.Background) && view.Color.Background != view.Color.TextPrimary, "generated palette " + view.Color.Background);
        }
        Check(ThemeManager.Presets.ToHashSet().SetEquals(ThemeManager.GetAvailableThemes()), "only new themes in clean profile");
        Check(!ThemeManager.Presets.Any(n => seen.Contains(ThemeManager.ReadPreset(n).Color.Background)), "smart colors independent of presets");
        Check(ThemeManager.ResolveName("Mist") == ThemeManager.DefaultName, "retired preset fallback");
        var t = ThemeManager.Load("星云", true);
        Check(!ThemeManager.IsPreset(t.Name) && t.Font.Item == 9, "smart mode ignores saved skin");
        VerifyIsolation(t);
        var options = new Settings { AutoHorizontal = true, HorizontalColumns = 2, HorizontalSingleLine = false };
        var groups = Enumerable.Range(0, 5).Select(i => new GroupLayoutInfo("CPU", [new MetricItem { Key = "CPU.Load" }])).ToList();
        var vertical = new UILayout(t);
        int single = vertical.Build(groups, 4, 1);
        int multi = vertical.Build(groups, 4, 3);
        Check(vertical.PanelWidth == 3 * t.Layout.Width && multi < single &&
            groups.All(g => !groups.Any(o => o != g && o.Bounds.IntersectsWith(g.Bounds))), "disjoint vertical columns");
        vertical.Build(groups, 4, 4, t.Layout.Width + 50);
        Check(vertical.PanelWidth == t.Layout.Width, "narrow screen fits one column");
        var items = Enumerable.Range(0, 5).Select(i => new Column { Top = new MetricItem { Key = "CPU.Load", ShortLabel = "CPU" } }).ToList();
        var strip = new HorizontalLayout(t, 200, LayoutMode.Horizontal, options);
        int two = strip.Build(items);
        Check(items[2].Bounds.Top == items[0].Bounds.Bottom + t.Layout.ItemGap && items[4].Bounds.Top > items[2].Bounds.Top,
            "horizontal wrapping");
        options.HorizontalSingleLine = true;
        int one = strip.Build(items);
        Check(one < two && items.All(c => c.BoundsBottom.IsEmpty), "single-row mode");
        new HorizontalLayout(t, 200, LayoutMode.Taskbar, options).Build(items, 48);
        Check(items.All(c => c.Bounds.Top == 0), "taskbar ignores desktop column count");
    }

    private static void VerifyIsolation(Theme theme)
    {
        var cfg = JsonSerializer.Deserialize<Settings>("""{"HorizontalFollowsTaskbar":true,"AutoHorizontal":true}""")!;
        cfg.TaskbarCustomLayout = true;
        cfg.HorizontalSingleLine = true;
        cfg.HorizontalInnerSpacing = 10;
        cfg.TaskbarSingleLine = true;
        var cpu = new MonitorItemConfig { Key = "CPU.Load", UserLabel = "浮窗负载", TaskbarLabel = "TB", UnitPanel = null,
            UnitTaskbar = "tb", VisibleInTaskbar = true, VisibleInPanel = true };
        cfg.MonitorItems = [cpu];
        var metric = new MetricItem { Key = cpu.Key, Label = cpu.DefaultLabel, ShortLabel = cpu.DefaultShort,
            BoundConfig = cpu, Value = 42, DisplayValue = 42 };
        var cols = UIController.PackColumns([metric], true);
        var layout = new HorizontalLayout(theme, 300, LayoutMode.Horizontal, cfg);
        var bar = new HorizontalLayout(theme, 300, LayoutMode.Taskbar, cfg);
        int Width(HorizontalLayout target)
        {
            target.Build(cols, 50);
            return target.PanelWidth;
        }
        byte[] Draw()
        {
            int height = layout.Build(cols);
            using var bmp = new Bitmap(layout.PanelWidth, height);
            using var g = Graphics.FromImage(bmp);
            HorizontalRenderer.Render(g, theme, cols, bmp.Width);
            using var stream = new MemoryStream();
            bmp.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }
        int original = Width(layout);
        var before = Draw();
        cpu.TaskbarLabel = "Different taskbar label";
        cpu.UnitTaskbar = "taskbar unit";
        cfg.TaskbarInnerSpacing = 90;
        cfg.TaskbarItemSpacing = 80;
        cfg.TaskbarFontSize = 18;
        cfg.TaskbarSingleLine = false;
        cfg.SyncToLanguage();
        Check(original == Width(layout) && before.SequenceEqual(Draw()), "taskbar edits do not alter horizontal pixels or width");
        Check(metric.GetFormattedText(false) == "42.0%" && metric.GetFormattedText(true) == "42.0taskbar unit", "separate default units");
        int oldBar = Width(bar);
        cpu.UserLabel = " ";
        cpu.UnitPanel = "";
        Check(Width(layout) < original && metric.GetFormattedText(false) == "42.0", "desktop hide label and unit");
        Check(Width(bar) == oldBar, "desktop edits do not alter taskbar width");
        cpu.UserLabel = "浮窗负载";
        cpu.UnitPanel = null;
        cfg.HorizontalInnerSpacing = 32;
        Check(Width(layout) > original && Width(bar) == oldBar, "independent inner spacing");
        Check(!JsonSerializer.Serialize(cfg).Contains("HorizontalFollowsTaskbar"), "legacy sort link retired");
        LanguageManager.ClearOverrides();
    }
}
