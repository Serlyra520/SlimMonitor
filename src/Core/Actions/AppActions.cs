using SlimMonitor.SystemServices;

namespace SlimMonitor.Core.Actions;

public static class AppActions
{
    // 提交草稿只重建一次主题、监控布局、任务栏和菜单。
    public static void ApplyAllSettings(Settings cfg, MainForm mainForm, UIController ui)
    {
        mainForm.ScheduleUpdates();

        LanguageManager.Load(cfg.Language);
        cfg.SyncToLanguage();
        HardwareMonitor.Instance?.RefreshHardwareConfig();
        mainForm.RevealForLayout();
        SetWindowAttributes(cfg, mainForm);
        UpdateLayout(cfg, ui, mainForm, ui.IsLayoutHorizontal, false);
        var existing = Application.OpenForms.OfType<TaskbarForm>().ToArray();
        ApplyVisibility(cfg, mainForm);
        foreach (var bar in existing)
            if (!bar.IsDisposed) bar.ReloadLayout();
    }

    public static void ApplyWindowAttributes(Settings cfg, MainForm form)
    {
        SetWindowAttributes(cfg, form);
        form.RebuildMenus();
    }

    private static void SetWindowAttributes(Settings cfg, MainForm form)
    {
        form.RefreshTopMost(forceReinsert: true);
        form.ConfigureRecovery();
        form.SetClickThrough(cfg.ClickThrough);
        if (cfg.AutoHide) form.InitAutoHideTimer();
        else form.StopAutoHideTimer();
        if (!cfg.SmartStyle) form.Opacity = Math.Clamp(cfg.Opacity, .1, 1);
    }

    internal static bool NeedsTray(Settings cfg) => cfg.HideTrayIcon && (cfg.HideMainForm || cfg.ClickThrough)
        && (!cfg.ShowTaskbar || cfg.TaskbarClickThrough);

    public static void ApplyVisibility(Settings cfg, MainForm form)
    {
        if (NeedsTray(cfg))
        {
            cfg.HideTrayIcon = false;
            cfg.Save();
        }
        if (cfg.HideTrayIcon) form.HideTrayIcon();
        else form.ShowTrayIcon();
        if (cfg.HideMainForm) form.Hide();
        else form.Show();
        form.ToggleTaskbar(cfg.ShowTaskbar);
        form.RebuildMenus();
    }

    public static void ApplyThemeAndLayout(Settings cfg, UIController? ui, MainForm form, bool? wasHorizontal = null, bool retainData = false)
    {
        form.RevealForLayout();
        UpdateLayout(cfg, ui, form, wasHorizontal ?? ui?.IsLayoutHorizontal ?? cfg.HorizontalMode, retainData);
        form.RebuildMenus();
        ReloadTaskbarWindows();
    }

    private static void UpdateLayout(Settings cfg, UIController? ui, MainForm form, bool wasHorizontal, bool retainData)
    {
        bool recenter = wasHorizontal != cfg.HorizontalMode && form.Visible && form.WindowState == FormWindowState.Normal;
        var previousSize = form.Size;
        var center = new Point(form.Left + form.Width / 2, form.Top + form.Height / 2);
        ui?.ApplyTheme(cfg.Skin, retainData);
        form.ApplyRoundedCorners();
        if (recenter) form.Location = new Point(center.X - form.Width / 2, center.Y - form.Height / 2);
        if (recenter || (previousSize != form.Size && form.Visible)) form.EnsureVisibleAndSavePos();
    }

    public static void ApplyMonitorLayout(UIController? ui, MainForm form, bool rebuildMenus = true)
    {
        HardwareMonitor.Instance?.RefreshHardwareConfig();
        form.RevealForLayout();
        ui?.RebuildLayout();
        if (rebuildMenus) form.RebuildMenus();
        ReloadTaskbarWindows();
    }

    private static void ReloadTaskbarWindows()
    {
        foreach (var bar in Application.OpenForms.OfType<TaskbarForm>().ToArray())
            bar.ReloadLayout();
    }
}
