using SlimMonitor.src.Core;
using SlimMonitor.src.Core.Actions;
using SlimMonitor.src.SystemServices;
using SlimMonitor.src.UI;
using SlimMonitor.src.UI.Controls;
using SlimMonitor.src.UI.Helpers;

namespace SlimMonitor;

public static class MenuManager
{
    public static ContextMenuStrip Build(MainForm form, Settings cfg, UIController? ui, string? targetPage = null)
    {
        var menu = new ContextMenuStrip();
        bool taskbar = targetPage == "Taskbar";

        ToolStripMenuItem Add(string key, string glyph, Action? activate = null)
        {
            var item = new ToolStripMenuItem(LanguageManager.T(key)) { Name = glyph };
            if (activate != null) item.Click += (_, _) => activate();
            menu.Items.Add(item);
            return item;
        }

        Add("Menu.SettingsPanel", "\uE713", () =>
        {
            using var editor = new SettingsForm(cfg, ui!, form, targetPage);
            editor.ShowDialog(form);
        });
        Add("Menu.RecoverOverlay", "\uE8A7", () => form.ShowMainWindow());
        menu.Items.Add(new ToolStripSeparator());

        var display = Add("Menu.DisplayMode", "\uE7F4");
        void Option(string key, bool selected, Action change)
        {
            var option = new ToolStripMenuItem(LanguageManager.T(key)) { Checked = selected };
            option.Click += (_, _) => change();
            display.DropDownItems.Add(option);
        }

        Option("Menu.Automatic", !cfg.UseCanvas, () => { if (cfg.UseCanvas) form.ToggleLayoutMode(); });
        Option("Menu.Canvas", cfg.UseCanvas, () => { if (!cfg.UseCanvas) form.ToggleLayoutMode(); });
        display.DropDownItems.Add(new ToolStripSeparator());
        Option("Menu.TaskbarShow", cfg.ShowTaskbar, () =>
        {
            cfg.ShowTaskbar = !cfg.ShowTaskbar;
            HardwareMonitor.Instance?.RefreshHardwareConfig();
            ui?.RebuildLayout();
            cfg.Save();
            AppActions.ApplyVisibility(cfg, form);
        });
        Option("Menu.TopMost", cfg.TopMost, () =>
        {
            cfg.TopMost = !cfg.TopMost;
            cfg.Save();
            AppActions.ApplyWindowAttributes(cfg, form);
        });
        Option("Editor.SmartStyle", cfg.SmartStyle, () =>
        {
            cfg.SmartStyle = !cfg.SmartStyle;
            AppActions.ApplyThemeAndLayout(cfg, ui, form, retainData: true);
            form.EnsureVisibleAndSavePos();
        });

        if (cfg.CanvasActive && !taskbar)
        {
            Add("Menu.EditCanvas", "\uE91B", () =>
            {
                using var editor = new SettingsForm(cfg, ui!, form, "Canvas");
                editor.ShowDialog(form);
            });
        }
        else
        {
            var metrics = MenuMonitorHelper.Build(form, cfg, ui, taskbar);
            metrics.Name = "\uE8FD";
            menu.Items.Add(metrics);
        }
        Add("Editor.LogTitle", "\uE9D9", () =>
        {
            var trend = Application.OpenForms.OfType<HardwareTrendForm>().FirstOrDefault();
            if (trend == null) new HardwareTrendForm(cfg, ui!.Log).Show();
            else
            {
                if (trend.WindowState == FormWindowState.Minimized) trend.WindowState = FormWindowState.Normal;
                trend.Activate();
            }
        });
        menu.Items.Add(new ToolStripSeparator());
        if (ReleaseUpdates.Available(cfg) is string version)
            Add("Updates.Open", "\uE896", () => SystemActions.OpenUrl(ReleaseUpdates.Releases)).Text =
                string.Format(LanguageManager.T("Updates.Found"), version);
        Add("Menu.Exit", "\uE7E8", () => form.Close());
        MonitorMenuRenderer.Style(menu);
        return menu;
    }
}
