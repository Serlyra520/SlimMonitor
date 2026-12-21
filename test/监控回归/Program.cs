using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using SlimMonitor;
using SlimMonitor.Core;
using SlimMonitor.UI.Helpers;

static class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Settings.GlobalBlockSave = true;
        if (args.Contains("--cover"))
        {
            using var cover = TestWindow();
            cover.Shown += async (_, _) =>
            {
                new MainFormWinHelper(cover).RefreshTopMost(true, true);
                Console.WriteLine("ready");
                await Task.Delay(8000);
                cover.Close();
            };
            Application.Run(cover);
            return;
        }

        if (args.Contains("--release")) { ReleaseTests.Run(args.Contains("--live")).GetAwaiter().GetResult(); return; }
        if (args.Contains("--audit")) { AuditTests.Run(); return; }
        if (args.Contains("--layouts")) { LayoutTests.Run(); return; }
        if (args.Contains("--calibration")) { CalibrationTests.Run(); return; }
        if (args.Contains("--smart-style")) { DisplayAndLogTests.TestStyle(args.Contains("--live")); return; }
        if (args.Contains("--display-log")) { DisplayAndLogTests.Run(args.Contains("--live")); return; }
        if (args.Contains("--metrics")) { MetricTests.Run(args.Contains("--live")); return; }
        if (args.Contains("--ui")) { FrontendTests.Run(); return; }
        if (args.Contains("--hotkey")) { TestHotkey(); return; }
        TestHistory();
        if (args.Contains("--windows")) TestOverlay();
    }

    static void Check(bool ok, string title)
    {
        if (!ok) throw new InvalidOperationException(title);
        Console.WriteLine("PASS " + title);
    }

    static void TestHistory()
    {
        var cfg = SettingsHelper.CreateInitial();
        cfg.Language = "zh";
        cfg.InitDefaultItems();
        cfg.MonitorItems.Add(new MonitorItemConfig { Key = "DASH.Weather" });
        cfg.InternAllStrings();
        Check(cfg.MonitorItems.All(x => x.Key != "DASH.Weather"), "legacy items");
        var live = new Settings { MemoryDisplayMode = 1 };
        typeof(Settings).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, live);
        cfg.DetectedRamTotalGB = 0;
        Check(MetricUtils.GetUnitStr("MEM.Load", 60, MetricUtils.UnitContext.Panel) == "%", "unknown capacity");
        Check(cfg.LogEnabled && cfg.ClickThrough && !cfg.HideTrayIcon && cfg.OverlayHotkey == (Keys.Control | Keys.F1), "default log and shortcut");
        Check(cfg.SmartStyle && !cfg.AutoHorizontal && !cfg.ShowTaskbar && !cfg.AlertTempEnabled &&
            cfg.MonitorItems.Where(m => m.VisibleInPanel).OrderBy(m => m.SortIndex).Select(m => m.Key)
            .SequenceEqual(new[]{"CPU.Load","CPU.Temp","CPU.Power","GPU.Load","GPU.Temp","GPU.Power","GPU.VRAM","MEM.Load","FPS"}), "desktop defaults");
        LanguageManager.Load(cfg.Language);
        ThemeManager.Load(cfg.Skin);
        var item = new MetricItem { Key = "CPU.Load", BoundConfig = new MonitorItemConfig { Key = "CPU.Load" }, ShortLabel = "CPU" };
        var clock = new MetricItem { Key = "DASH.Time", TextValue = "11:21:00", ShortLabel = " " };
        var layout = new HorizontalLayout(ThemeManager.Current, 300, LayoutMode.Taskbar, cfg);
        layout.Build([new Column { Top = item, Bottom = clock }], 48);
        item.DisplayValue = 100;
        clock.TextValue = "11:21:01";
        Check(!layout.NeedsLayout(), "fixed width readings");
        clock.TextValue = "11:21";
        Check(layout.NeedsLayout(), "dynamic label width");
        using var trendTest = new TrendChartControl { Size = new Size(540, 280) };
        var seriesTest = new TrendChartSeries { Key = "CPU.Load", Label = "CPU", Color = Color.Teal };
        for (int i = 0; i < 200; i++) seriesTest.Points.Add(new TrendChartPoint
            { Time = DateTime.Today.AddMinutes(i), Avg = i % 100, Max = i % 100, Min = i % 100 });
        trendTest.SetSeries([seriesTest]);
        using var bitmap = new Bitmap(600, 300);
        trendTest.DrawToBitmap(bitmap, trendTest.ClientRectangle);
        trendTest.SetHighlightedSeries(seriesTest.Key);
        trendTest.DrawToBitmap(bitmap, trendTest.ClientRectangle);
        trendTest.Width = 600;
        trendTest.Threshold = 77;
        trendTest.DrawToBitmap(bitmap, trendTest.ClientRectangle);
        Check(trendTest.HighlightKey == seriesTest.Key, "trend cache resize and highlight");
        var log = new MonitorLog();
        cfg.LogEnabled = true;
        for (int i = 0; i < 2000; i++) log.Record(cfg, _ => i % 2 == 0 ? 0 : 1024, new DateTimeOffset(DateTime.Today).AddSeconds(i));
        using var trend = new HardwareTrendForm(cfg, log);
        var rows = log.Snapshot();
        var series = HardwareTrendForm.BuildSeries(rows, 0, rows[0].Columns[0], Color.Teal);
        Check(series.Points.Count == 1000 && series.Points[0] is { Avg: 512, Count: 2, Min: 0, Max: 1024 },
            "chart aggregation preserves extremes");
    }

    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, int msg, nint w, nint l);
    static void TestHotkey()
    {
        var cfg = Settings.Load();
        cfg.HideTrayIcon = true;
        cfg.ShowTaskbar = false;
        cfg.LogEnabled = false;
        cfg.OverlayHotkey = Keys.Control | Keys.F1;
        cfg.MonitorItems.ForEach(m => m.VisibleInPanel = m.Key == "MEM.Load");
        using var main = new MainForm { Opacity = 0 };
        using var other = TestWindow();
        var probe = new OverlayHotkey();
        main.Show();
        Application.DoEvents();
        try
        {
            var hotkey = (OverlayHotkey)typeof(MainForm).GetField("_hotkey", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
            Check(hotkey.Matches(2) && !probe.TrySet(other.Handle, cfg.OverlayHotkey), "exclusive Ctrl+F1 registration");
            var before = GetForegroundWindow();
            SendMessage(main.Handle, 0x312, 2, 0);
            Check(!main.Visible && cfg.HideMainForm, "WM_HOTKEY hides overlay");
            SendMessage(main.Handle, 0x312, 2, 0);
            Check(main.Visible && !cfg.HideMainForm && GetForegroundWindow() == before, "show without activation");
            Check(probe.TrySet(other.Handle, Keys.Control | Keys.Shift | Keys.F9) &&
                !main.TryHotkey(Keys.Control | Keys.Shift | Keys.F9) && hotkey.Matches(2), "conflict preserves prior binding");
            probe.Release();
            Check(main.TryHotkey(Keys.Control | Keys.Shift | Keys.F9) && probe.TrySet(other.Handle, cfg.OverlayHotkey), "rebind releases previous shortcut");
            Check(main.TryHotkey(Keys.None) && probe.TrySet(other.Handle, Keys.Control | Keys.Shift | Keys.F9), "disable releases registration");
            Check(!main.TryHotkey(Keys.A), "no unmodified letters");
        }
        finally { probe.Release(); main.Close(); }
    }

    static Form TestWindow() => new()
    {
        Text = "SlimMonitor test", FormBorderStyle = FormBorderStyle.None,
        StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(90, 95, 160, 85),
        ShowInTaskbar = false, BackColor = Color.DarkSlateGray
    };

    static void TestOverlay()
    {
        using var form = TestWindow();
        var cfg = new Settings { ScreenDevice = "missing", Position = new Point(80000, 90000) };
        var win = new MainFormWinHelper(form);
        using var biz = new MainFormBizHelper(form, cfg, null!, win);
        var tick = typeof(MainFormBizHelper).GetMethod("TopMostTick", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Action<object, EventArgs>>(biz);
        form.Shown += async (_, _) =>
        {
            win.RefreshTopMost(true, true);
            var exe = Environment.ProcessPath!;
            var command = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true };
            if (Path.GetFileNameWithoutExtension(exe) == "dotnet") command.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            command.ArgumentList.Add("--cover");
            using var child = Process.Start(command)!;
            try
            {
                await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
                Check(win.IsCovered() && win.IsTopMostStyleApplied(), "covered while topmost");
                var foreground = GetForegroundWindow();
                biz.StartTopMostTimer();
                await Task.Delay(2400);
                Check(!win.IsCovered() && win.IsTopMostStyleApplied(), "uncovered");
                Check(GetForegroundWindow() == foreground, "foreground unchanged");
                cfg.HideMainForm = true;
                form.Hide();
                tick(form, EventArgs.Empty);
                Check(!form.Visible, "intentional hide");
                cfg.HideMainForm = false;
                tick(form, EventArgs.Empty);
                Check(form.Visible, "unexpected hide");
                form.Location = cfg.Position;
                tick(form, EventArgs.Empty);
                Check(Screen.FromControl(form).WorkingArea.Contains(form.Bounds), "offscreen");
                form.TopMost = false;
                tick(form, EventArgs.Empty);
                Check(win.IsTopMostStyleApplied(), "lost style");
                cfg.TopMost = false;
                form.TopMost = false;
                tick(form, EventArgs.Empty);
                Check(!win.IsTopMostStyleApplied(), "disabled");
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                Environment.ExitCode = 1;
            }
            finally
            {
                if (!child.HasExited) child.Kill();
                form.Close();
            }
        };
        Application.Run(form);
    }
}
