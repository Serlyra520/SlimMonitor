using System.Drawing.Drawing2D;
using SlimMonitor.Core;

namespace SlimMonitor.UI.Controls;

internal sealed class VisibilityButton : Button
{
    private bool _shown;
    public bool Shown
    {
        get => _shown;
        set
        {
            _shown = value;
            AccessibleDescription = LanguageManager.T(value ? "Editor.Hide" : "Editor.Show");
            Invalidate();
        }
    }

    public VisibilityButton()
    {
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? UIColors.CardBg);
        Draw(e.Graphics, ClientRectangle, Shown, Focused || ClientRectangle.Contains(PointToClient(Cursor.Position)), DeviceDpi / 96f);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }

    internal static void Draw(Graphics g, Rectangle bounds, bool shown, bool hot, float scale)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = Math.Min(Math.Min(bounds.Width, bounds.Height), (int)Math.Round(28 * scale));
        int x = bounds.Left + bounds.Width / 2, y = bounds.Top + bounds.Height / 2;
        if (hot || !shown)
            UIColors.Round(g, new Rectangle(x - size / 2, y - size / 2, size, size), size / 4,
                hot ? UIColors.NavSelected : UIColors.GroupHeader);
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        Color ink = shown ? UIColors.Primary : UIColors.TextSub;
        using var pen = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawBezier(pen, -8, 0, -4, -7, 4, -7, 8, 0);
        g.DrawBezier(pen, -8, 0, -4, 7, 4, 7, 8, 0);
        if (shown) g.FillEllipse(UIUtils.GetBrush(ink), -2.5f, -2.5f, 5, 5);
        else g.DrawLine(pen, -7, -7, 7, 7);
        g.Restore(state);
    }
}
