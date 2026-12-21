using System.Runtime.InteropServices;
using SlimMonitor.Core;

namespace SlimMonitor.UI.Helpers;

internal sealed class AdaptiveAppearance : IDisposable
{
    private readonly Form _form;
    private readonly Settings _cfg;
    private readonly System.Windows.Forms.Timer _timer = new();
    private Style? _style;
    private Theme? _view;
    private int _generation;
    private bool _pending;
    internal bool HasPalette => _style.HasValue;

    internal AdaptiveAppearance(Form form, Settings cfg)
    {
        _form = form;
        _cfg = cfg;
        _timer.Tick += Check;
        form.VisibleChanged += VisibilityChanged;
    }

    internal static float TextFactor(Rectangle workArea, float dpi)
    {
        // 字体本身已按 Windows DPI 缩放。只根据剩余的逻辑空间微调。
        float width = workArea.Width / dpi, height = workArea.Height / dpi;
        return width >= 2200 && height >= 1150 ? 1.11f :
               width >= 1650 && height >= 920 ? 1.055f : 1f;
    }

    internal static (float Scale, float Text) Sizing(Settings cfg, Rectangle workArea, float dpi)
    {
        if (!cfg.SmartStyle) return ((float)cfg.UIScale, (float)cfg.UIScale);
        // 色调变化不应引起窗口跳动。尺寸只跟随屏幕、DPI 和布局。
        float text = TextFactor(workArea, dpi);
        float scale = MathF.Round((1 + (text - 1) * .75f) * 100) / 100;
        float fit = cfg.CanvasActive
            ? Math.Min(workArea.Width / (dpi * cfg.Canvas.Width), workArea.Height / (dpi * cfg.Canvas.Height))
            : cfg.HorizontalMode ? scale : workArea.Width / (dpi * Math.Max(1, cfg.PanelWidth));
        if (!cfg.CanvasActive && !cfg.HorizontalMode)
        {
            var groups = cfg.MonitorItems.Where(m => m.VisibleInPanel).GroupBy(m => m.UIGroup).ToArray();
            int columns = Math.Max(1, Math.Min(cfg.VerticalColumns, (int)(workArea.Width / Math.Max(1, dpi * cfg.PanelWidth * scale))));
            int total = 0, tallest = 0;
            foreach (var group in groups)
            {
                int rows = group.Key is "DISK" or "NET" or "DATA" ? (group.Count() + 1) / 2 : group.Count();
                int height = rows * 43 + (cfg.HiddenGroupTitles.Contains(group.Key) ? 0 : 42);
                total += height;
                tallest = Math.Max(tallest, height);
            }
            fit = Math.Min(fit, workArea.Height / (dpi * (40 + Math.Max(tallest, total / columns))));
        }
        scale = Math.Min(scale, fit);
        return (scale, Math.Min(text, scale * 1.04f));
    }

    internal readonly record struct Style(bool Light, double Opacity, bool Backdrop, int Hue, int Tone);

    internal static Style Select(double luminance, double range, Color tint = default)
    {
        // 量化输入，避免轻微噪声不断触发重绘和新颜色分配。
        int chroma = Math.Max(tint.R, Math.Max(tint.G, tint.B)) - Math.Min(tint.R, Math.Min(tint.G, tint.B));
        int hue = chroma < 24 ? 195 : (int)Math.Round((tint.GetHue() + 20) / 15) * 15 % 360;
        int tone = (int)Math.Round(Math.Clamp(luminance, 0, 1) * 10);
        double opacity = (91 + Math.Min(7, Math.Round(range * 14))) / 100;
        return new(luminance >= .38, opacity, range > .30 || luminance is > .08 and < .68, hue, tone);
    }

    internal static async Task<Style?> DetectAsync(Rectangle bounds, Rectangle screen, Style? current)
    {
        Style? Read() => Sample(bounds, screen) is { } s ? Select(s.Mean, s.Range, s.Tint) : null;
        var candidate = await Task.Run(Read).ConfigureAwait(false);
        if (candidate == null || current == null || candidate == current) return candidate;

        // 跨过窗口动画或瞬时遮挡。仅在需要切换时多采一次，稳定时不增加检测开销。
        await Task.Delay(180).ConfigureAwait(false);
        return Read() == candidate ? candidate : current;
    }

    internal static Theme Palette(Theme theme, Style style) =>
        theme.WithColors(LanguageManager.T("Menu.Auto"), SmartColors.Create(style.Light, style.Hue, style.Tone));

    public Theme Resolve(Theme theme) => _style is { } style ? _view ??= Palette(theme, style) : theme;

    private void VisibilityChanged(object? sender, EventArgs e)
    {
        if (_form.Visible) Reset();
        else Pause();
    }

    internal void Pause()
    {
        _generation++;
        _timer.Stop();
    }

    public void Reset()
    {
        Pause();
        _view = null;
        if (!_cfg.SmartStyle) _style = null;
        _form.Opacity = _cfg.SmartStyle ? _style?.Opacity ?? .95 : Math.Clamp(_cfg.Opacity, .1, 1);
        _form.Invalidate();
        if (!_cfg.SmartStyle || !_form.Visible) return;
        // 先等窗口定位和菜单关闭，再读取新位置周边的颜色。
        _timer.Interval = 180;
        _timer.Start();
    }

    private bool CanSample => _cfg.SmartStyle && _form.Visible && !_form.IsDisposed && !_form.Disposing &&
        _form.WindowState != FormWindowState.Minimized && _form.ContextMenuStrip?.Visible != true &&
        _form is not MainForm { DockedAway: true };

    private async void Check(object? sender, EventArgs e)
    {
        if (_pending) return;
        _timer.Interval = 3000;
        if (!CanSample) return;
        int generation = _generation;
        var bounds = _form.Bounds;
        var screen = Screen.FromRectangle(bounds).Bounds;
        _pending = true;
        try
        {
            var result = await DetectAsync(bounds, screen, _style);
            if (generation != _generation || !CanSample || bounds != _form.Bounds || result is not { } next) return;
            if (_style == next) return;
            _style = next;
            _view = null;
            _form.Opacity = next.Opacity;
            _form.Invalidate();
        }
        catch (Exception ex) { DiagnosticsLog.Write("Appearance", ex); }
        finally { _pending = false; }
    }

    public void Dispose()
    {
        Pause();
        _form.VisibleChanged -= VisibilityChanged;
        _timer.Dispose();
    }

    internal static (double Mean, double Range, Color Tint)? Sample(Rectangle bounds, Rectangle screen)
    {
        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;
        try { return Measure(bounds, screen, (x, y) => GetPixel(dc, x, y)); }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    internal static (double Mean, double Range, Color Tint)? Measure(Rectangle bounds, Rectangle screen, Func<int, int, uint> pixel)
    {
        static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        Span<(double Luminance, uint Pixel)> samples = stackalloc (double, uint)[12];
        int count = 0;
        for (int i = 1; i <= 3; i++)
        {
            int x = bounds.Left + bounds.Width * i / 4, y = bounds.Top + bounds.Height * i / 4;
            for (int side = 0; side < 4; side++)
            {
                var (px, py) = side switch
                {
                    0 => (x, bounds.Top - 12),
                    1 => (x, bounds.Bottom + 12),
                    2 => (bounds.Left - 12, y),
                    _ => (bounds.Right + 12, y)
                };
                if (!screen.Contains(px, py)) continue;
                uint rgb = pixel(px, py);
                if (rgb == uint.MaxValue) continue;
                samples[count++] = (.2126 * Linear((rgb & 255) / 255d) + .7152 * Linear(((rgb >> 8) & 255) / 255d)
                    + .0722 * Linear(((rgb >> 16) & 255) / 255d), rgb);
            }
        }
        if (count < 3) return null;
        samples = samples[..count];
        samples.Sort();
        // 去掉孤立的高光和阴影。只剩一侧可采样时保留全部有效点。
        if (count >= 6) samples = samples[1..^1];
        double sum = 0;
        int r = 0, g = 0, b = 0;
        foreach (var (luminance, rgb) in samples)
        {
            sum += luminance;
            r += (int)(rgb & 255);
            g += (int)((rgb >> 8) & 255);
            b += (int)((rgb >> 16) & 255);
        }
        int n = samples.Length;
        return (sum / n, samples[^1].Luminance - samples[0].Luminance, Color.FromArgb(r / n, g / n, b / n));
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
}
