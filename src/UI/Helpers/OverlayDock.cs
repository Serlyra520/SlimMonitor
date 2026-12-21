namespace SlimMonitor.UI.Helpers;

internal enum DockEdge { None, Left, Right, Top, Bottom }

internal static class OverlayDock
{
    // 使用鼠标所在屏幕的工作区，移动基准始终为原始抓取点。
    public static Point Snap(Rectangle bounds, Rectangle area, int tolerance)
    {
        int Axis(int pos, int start, int end)
        {
            int closest = Math.Abs(pos - start) <= Math.Abs(pos - end) ? start : end;
            return Math.Abs(pos - closest) <= tolerance ? closest : pos;
        }
        return new Point(Axis(bounds.X, area.Left, area.Right - bounds.Width),
            Axis(bounds.Y, area.Top, area.Bottom - bounds.Height));
    }

    public static (DockEdge Edge, Point Hidden) Target(Rectangle bounds, Rectangle area,
        IEnumerable<Rectangle> screens, int tolerance, int strip)
    {
        DockEdge best = DockEdge.None;
        Point hidden = bounds.Location;
        int nearest = tolerance + 1;
        void Consider(DockEdge edge, int distance, Point target)
        {
            distance = Math.Abs(distance);
            if (edge is DockEdge.Left or DockEdge.Right && bounds.Height <= area.Height)
                target.Y = Math.Clamp(target.Y, area.Top, area.Bottom - bounds.Height);
            if (edge is DockEdge.Top or DockEdge.Bottom && bounds.Width <= area.Width)
                target.X = Math.Clamp(target.X, area.Left, area.Right - bounds.Width);
            if (distance >= nearest) return;
            var outside = new Rectangle(target, bounds.Size);
            // 隐藏部分不得进入相邻显示器或盖住任务栏。
            foreach (var screen in screens)
            {
                var visible = Rectangle.Intersect(outside, screen);
                if (visible.Width > 0 && visible.Height > 0 &&
                    (!area.Contains(visible) || Math.Min(visible.Width, visible.Height) > strip)) return;
            }
            nearest = distance;
            best = edge;
            hidden = target;
        }
        if (bounds.Width > strip && bounds.Height > strip && bounds.IntersectsWith(area))
        {
            Consider(DockEdge.Left, bounds.Left - area.Left, new(area.Left + strip - bounds.Width, bounds.Top));
            Consider(DockEdge.Right, area.Right - bounds.Right, new(area.Right - strip, bounds.Top));
            Consider(DockEdge.Top, bounds.Top - area.Top, new(bounds.Left, area.Top + strip - bounds.Height));
            Consider(DockEdge.Bottom, area.Bottom - bounds.Bottom, new(bounds.Left, area.Bottom - strip));
        }
        return (best, hidden);
    }

    internal static Point Interpolate(Point from, Point to, double fraction)
    {
        double t = Math.Clamp(fraction, 0, 1);
        double eased = 1 - (1 - t) * (1 - t) * (1 - t);
        return new Point((int)Math.Round(from.X + (to.X - from.X) * eased),
            (int)Math.Round(from.Y + (to.Y - from.Y) * eased));
    }
}
