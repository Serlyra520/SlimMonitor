using System.Windows.Automation;
using SlimMonitor.Core;

namespace SlimMonitor.UI.Helpers;

// 只读任务栏按钮边界，不查询程序标题，也不调整 Explorer 的按钮位置。
internal sealed class TaskbarSpace
{
    private Rectangle[] _buttons = [];
    private Task<Rectangle[]>? _pending;
    private (IntPtr Window, Rectangle Bounds) _target;
    private long _next;

    internal bool Measured => _buttons.Length > 0;

    internal Rectangle Place(IntPtr window, Rectangle bar, int right, int desired, int width, int gap)
    {
        long now = Environment.TickCount64;
        if (_target != (window, bar))
        {
            _target = (window, bar);
            _buttons = [];
            _pending = null;
            _next = 0;
        }
        if (_pending?.IsCompleted == true)
        {
            if (_pending.IsCompletedSuccessfully) _buttons = _pending.Result;
            else if (_pending.Exception != null) DiagnosticsLog.Write("Taskbar.Buttons", _pending.Exception.GetBaseException());
            _pending = null;
        }
        if (_pending == null && now >= _next)
        {
            _next = now + 10000;
            _pending = Task.Run(() => ReadButtons(window, bar));
        }
        return Fit(_buttons, bar, right, desired, width, gap);
    }

    internal static Rectangle Fit(Rectangle[] buttons, Rectangle bar, int right, int desired, int width, int gap)
    {
        int start = bar.Left;
        Rectangle best = Rectangle.Empty;
        void Consider(int end)
        {
            if (start >= end) return;
            int size = Math.Min(width, end - start);
            int x = Math.Clamp(desired, start, end - size);
            if (size > best.Width || size == best.Width && Math.Abs(x - desired) < Math.Abs(best.Left - desired))
                best = new Rectangle(x, bar.Top, size, bar.Height);
        }
        foreach (var button in buttons)
        {
            if (button.Left >= right) break;
            Consider(button.Left - gap);
            start = Math.Max(start, button.Right + gap);
        }
        Consider(right);
        return best;
    }

    internal static Rectangle[] ReadButtons(IntPtr window, Rectangle bar)
    {
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        var root = AutomationElement.FromHandle(window);
        using var scope = cache.Activate();
        var children = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        var buttons = new List<Rectangle>();
        foreach (AutomationElement element in children)
        {
            var info = element.Cached;
            var r = info.BoundingRectangle;
            if (info.IsOffscreen || r.IsEmpty || r.Width <= 0 || r.Width >= bar.Width || r.Height <= 0) continue;
            var rect = Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top),
                (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
            if (rect.IntersectsWith(bar)) buttons.Add(rect);
        }
        return buttons.OrderBy(r => r.Left).ToArray();
    }
}
