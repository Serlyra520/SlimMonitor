using SlimMonitor.Core;
using SlimMonitor.UI.Controls;

namespace SlimMonitor.ThemeEditor;

internal sealed class ThemePreviewControl : Panel
{
    private readonly Settings _cfg;
    private readonly List<GroupLayoutInfo> _groups;
    private readonly Dictionary<string, MetricItem> _samples;
    private readonly Panel _display = new BufferedPanel();
    private Theme? _theme;
    private bool _canvas;
    private List<Column> _strip = [];

    public ThemePreviewControl(Settings cfg)
    {
        _cfg = cfg;
        _canvas = cfg.CanvasActive;
        _samples = Samples(cfg);
        _groups = cfg.MonitorItems.Where(i => i.VisibleInPanel).OrderBy(i => i.SortIndex)
            .GroupBy(i => i.UIGroup).Select(group => new GroupLayoutInfo(group.Key,
                group.Select(i => _samples[i.Key]).ToList())
                { HideTitle = cfg.HiddenGroupTitles.Contains(group.Key), Label = cfg.GroupAliases.GetValueOrDefault(group.Key, LanguageManager.T("Groups." + group.Key)) }).ToList();
        BackColor = UIColors.NavHover;
        AutoScroll = true;
        Controls.Add(_display);
        _display.Paint += (_, e) =>
        {
            if (_theme == null) return;
            if (_canvas) CanvasRenderer.Draw(e.Graphics, _cfg.Canvas, _theme, _theme.Layout.LayoutScale, _samples);
            else if (_cfg.AutoHorizontal) HorizontalRenderer.Render(e.Graphics, _theme, _strip, _display.Width);
            else UIRenderer.Render(e.Graphics, _groups, _theme);
        };
        Resize += (_, _) => CenterPreview();
    }

    internal static Dictionary<string, MetricItem> Samples(Settings cfg)
    {
        var samples = new Dictionary<string, MetricItem>();
        foreach (var item in cfg.MonitorItems)
        {
            float value = MetricUtils.GetType(item.Key) switch
            {
                MetricType.Temperature => 47, MetricType.Frequency => 3600,
                MetricType.DataSpeed => item.Key.EndsWith("Up") || item.Key.EndsWith("Write") ? 384000 : 12300000,
                MetricType.RPM => 1250, MetricType.FPS => 120,
                MetricType.Power => item.Key == "GPU.Power" ? 168 : 46, MetricType.Voltage => item.Key == "CPU.Voltage" ? 1.16f : 12.4f,
                MetricType.Current => 2.4f, MetricType.DataSize => 1342177280f, _ => item.Key == "GPU.Load" ? 28 : 42
            };
            var metric = new MetricItem(cfg) { Key = item.Key, Label = item.DefaultLabel,
                BoundConfig = item, Value = value, DisplayValue = value };
            if (item.Key.StartsWith("DASH.")) metric.TextValue = item.Key switch
            {
                "DASH.Time" => "12:30", "DASH.Uptime" => "2 h", "DASH.IP" => "192.168.1.2", _ => "Desktop"
            };
            samples[item.Key] = metric;
        }
        return samples;
    }

    public void SetTheme(Theme source, bool canvas)
    {
        _canvas = canvas;
        _theme?.DisposeFonts();
        _theme = new Theme { Font = source.Font, Layout = source.Layout.Copy(), Color = source.Color };
        float dpi = DeviceDpi / 96f;
        var sizing = SlimMonitor.UI.Helpers.AdaptiveAppearance.Sizing(_cfg, Screen.FromControl(this).WorkingArea, dpi);
        _theme.Scale(dpi, sizing.Scale, sizing.Text);
        float scale = _theme.Layout.LayoutScale;
        _theme.Layout.Width = (int)(_cfg.PanelWidth * scale);
        if (canvas)
            _display.Size = Size.Round(new SizeF(_cfg.Canvas.Width * scale, _cfg.Canvas.Height * scale));
        else if (_cfg.AutoHorizontal)
        {
            _strip = UIController.PackColumns(_groups.SelectMany(g => g.Items), _cfg.HorizontalSingleLine);
            var strip = new HorizontalLayout(_theme, Width, LayoutMode.Horizontal, _cfg, this);
            int height = strip.Build(_strip, availableWidth: Math.Max(200, Width - 48));
            _display.Size = new Size(strip.PanelWidth, height);
        }
        else
        {
            var layout = new UILayout(_theme);
            int height = layout.Build(_groups, _cfg.BarHeight, _cfg.VerticalColumns, Screen.FromControl(this).WorkingArea.Width);
            _display.Size = new Size(layout.PanelWidth, height);
        }
        CenterPreview();
        _display.Invalidate();
    }

    private void CenterPreview()
    {
        _display.Location = new Point(Math.Max(0, (ClientSize.Width - _display.Width)/2) + AutoScrollPosition.X,
            Math.Max(0, (ClientSize.Height - _display.Height)/2) + AutoScrollPosition.Y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _theme?.DisposeFonts();
        base.Dispose(disposing);
    }
}
