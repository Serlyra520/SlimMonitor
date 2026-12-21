using SlimMonitor.src.Core;

namespace SlimMonitor.src.UI.Helpers;

public sealed class TaskbarTooltipHelper : IDisposable
{
    private readonly Form _targetForm;
    private readonly Settings _cfg;
    private readonly UIController _ui;
    private readonly TaskbarBizHelper _appearance;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 120 };
    private LiteTooltipForm? _tip;
    private long _entered;

    public TaskbarTooltipHelper(Form targetForm, Settings cfg, UIController ui, TaskbarBizHelper appearance)
    {
        (_targetForm, _cfg, _ui, _appearance) = (targetForm, cfg, ui, appearance);
        _poll.Tick += (_, _) => Poll();
        ReloadMode();
    }

    public void ReloadMode()
    {
        Hide();
        _poll.Enabled = _cfg.TaskbarHoverShowAll;
    }

    public void Hide()
    {
        _entered = 0;
        _tip?.Hide();
    }

    private bool Hovering() => _cfg.TaskbarHoverShowAll && _targetForm.IsHandleCreated && _targetForm.Visible &&
        _targetForm is not TaskbarForm { IsMenuOpen: true } &&
        _targetForm.RectangleToScreen(_targetForm.ClientRectangle).Contains(Cursor.Position);

    private void Poll()
    {
        if (!Hovering()) { Hide(); return; }
        if (_entered == 0) _entered = Environment.TickCount64;
        if (_tip?.Visible != true && Environment.TickCount64 - _entered >= 240) UpdateContent();
    }

    public void UpdateContent()
    {
        if (_entered == 0 || Environment.TickCount64 - _entered < 240) return;
        if (!Hovering()) { Hide(); return; }
        var groups = _ui.GetTaskbarDetails();
        if (groups.Count == 0) { Hide(); return; }
        var theme = _appearance.TooltipTheme;
        var scale = Math.Max(.5f, theme.Layout.LayoutScale);
        var font = theme.FontItem;
        int width = (int)(160 * scale);
        foreach (var group in groups)
            foreach (var item in group.Items)
                width = Math.Max(width, TextRenderer.MeasureText(item.Label + "   " + item.GetFormattedText(true), font).Width + (int)(32 * scale));
        var rect = _targetForm.RectangleToScreen(_targetForm.ClientRectangle);
        width = Math.Min(width, Screen.FromRectangle(rect).WorkingArea.Width / 2);
        _tip ??= new LiteTooltipForm();
        _tip.SetData(groups, theme, _appearance.TooltipOpacity, width, scale, _cfg.GetStyle().Bold);
        _tip.UpdatePosition(rect, Cursor.Position);
        if (!_tip.Visible) _tip.Show();
    }

    public void Dispose()
    {
        _poll.Dispose();
        _tip?.Dispose();
    }
}
