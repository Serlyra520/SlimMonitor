using SlimMonitor.src.Core;
using SlimMonitor.src.Core.Actions;

namespace SlimMonitor.src.UI.Helpers;

public static class MenuMonitorHelper
{
    public static ToolStripMenuItem Build(MainForm form, Settings cfg, UIController? ui, bool isTaskbarMode)
    {
        var root = new ToolStripMenuItem(LanguageManager.T("Menu.MonitorItemDisplay"));
        var groups = cfg.MonitorItems.OrderBy(m => isTaskbarMode ? m.TaskbarSortIndex : m.SortIndex)
            .GroupBy(m => m.UIGroup);

        void Commit()
        {
            cfg.Save();
            AppActions.ApplyMonitorLayout(ui, form, rebuildMenus: false);
        }

        foreach (var group in groups)
        {
            string title = LanguageManager.GetOriginal("Groups." + group.Key);
            if (!isTaskbarMode) title = cfg.GroupAliases.GetValueOrDefault(group.Key, title);
            var section = new ToolStripMenuItem(title);
            root.DropDownItems.Add(section);
            // 保留面板双列指标的一键切换。
            if (!isTaskbarMode && group.Key is "DISK" or "NET" or "DATA")
            {
                section.Checked = group.Any(m => m.VisibleInPanel);
                section.CheckOnClick = true;
                section.Click += (_, _) =>
                {
                    foreach (var item in group) item.VisibleInPanel = section.Checked;
                    Commit();
                };
                continue;
            }
            foreach (var item in group)
            {
                string label = isTaskbarMode || string.IsNullOrWhiteSpace(item.UserLabel) ? item.DefaultLabel : item.UserLabel;
                string shortName = string.IsNullOrEmpty(item.TaskbarLabel) ? item.DefaultShort : item.TaskbarLabel;
                if (isTaskbarMode && !string.IsNullOrWhiteSpace(shortName) && shortName != label)
                    label += $" ({shortName})";

                var choice = new ToolStripMenuItem(label)
                {
                    Tag = item, CheckOnClick = true,
                    Checked = isTaskbarMode ? item.VisibleInTaskbar : item.VisibleInPanel
                };
                bool calibrate = HardwareCalibration.Supports(item.Key);
                if (calibrate) choice.ToolTipText = LanguageManager.T("Menu.CalibrationTip");
                choice.Click += (_, _) =>
                {
                    if (isTaskbarMode) item.VisibleInTaskbar = choice.Checked;
                    else item.VisibleInPanel = choice.Checked;
                    bool prompt = choice.Checked && calibrate && !cfg.MaxLimitTipShown;
                    if (prompt) cfg.MaxLimitTipShown = true;
                    Commit();
                    if (prompt && MessageBox.Show(LanguageManager.T("Editor.CalibrateNow"), "SlimMonitor",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        using var settings = new SettingsForm(cfg, ui!, form, "System");
                        settings.ShowDialog(form);
                    }
                };
                section.DropDownItems.Add(choice);
            }
        }
        return root;
    }
}
