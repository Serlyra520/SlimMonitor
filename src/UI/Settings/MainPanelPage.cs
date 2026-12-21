using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using SlimMonitor.Core;
using SlimMonitor.UI.Controls;
using SlimMonitor.UI.Helpers;
using System.Diagnostics;
using SlimMonitor.SystemServices;

namespace SlimMonitor.UI.SettingsPage
{
    internal static class PanelOptions
    {
        public static readonly int[] Widths = { 180, 200, 220, 240, 260, 280, 300, 360, 420, 480, 540, 600, 660, 720, 780, 840, 900, 960, 1020, 1080, 1140, 1200 };
        public static readonly int[] Scales = [200, 175, 150, 125, 100, 90, 85, 80, 75, 70, 60, 50];
        public static readonly int[] Opacity = [100, 95, 90, 85, 80, 75, 70, 60, 50, 40, 30, 20, 10];
    }

    public class MainPanelPage : GroupedSettingsPage
    {
        protected override void BuildGroups()
        {
            var appearance = new SlimSettingsGroup(LanguageManager.T("Menu.Appearance"));
            var mode = appearance.AddComboIndex(this, "Menu.DisplayMode",
                [LanguageManager.T("Menu.Automatic"), LanguageManager.T("Menu.Canvas")],
                () => Config.UseCanvas ? 1 : 0, index => Config.UseCanvas = index == 1);
            var themes = appearance.AddCombo(this, "Menu.Theme", ThemeManager.GetAvailableThemes(),
                () => Config.Skin, v => { if (!Config.SmartStyle) Config.Skin = v; });
            var edit = new SlimButton(LanguageManager.T("Menu.ThemeEditor"));
            edit.Click += (_, _) =>
            {
                using var editor = new ThemeEditor.ThemeEditorForm(Config, name => Config.Skin = name);
                editor.ShowDialog(this);
                var current = Config.Skin;
                themes.Items.Clear();
                themes.Items.AddRange(ThemeManager.GetAvailableThemes().ToArray());
                themes.SelectedItem = current;
            };
            appearance.AddHeaderAction(edit);

            var opacity = appearance.AddCombo(this, "Menu.Opacity", PanelOptions.Opacity.Select(n => n + "%"),
                () => Math.Round(Config.Opacity * 100) + "%", s => Config.Opacity = MetricUtils.ParseInt(s) / 100d);
            var scale = appearance.AddCombo(this, "Menu.Scale", PanelOptions.Scales.Select(n => n + "%"),
                () => Math.Round(Config.UIScale * 100) + "%", s => Config.UIScale = MetricUtils.ParseInt(s) / 100d);
            var smart = new SlimCheck(Config.SmartStyle);
            var caption = smart.WithCaption(LanguageManager.T("Editor.SmartStyle"));
            caption.Size = caption.PreferredSize;
            appearance.AddHeaderAction(caption);

            string automatic = LanguageManager.T("Menu.Auto");
            bool autoItemAdded = false;
            void UpdateStyle()
            {
                edit.Enabled = themes.Enabled = scale.Enabled = opacity.Enabled = !smart.Checked;
                if (smart.Checked && !themes.Items.Contains(automatic))
                {
                    themes.Items.Add(automatic);
                    autoItemAdded = true;
                }
                else if (!smart.Checked && autoItemAdded)
                {
                    themes.Items.Remove(automatic);
                    autoItemAdded = false;
                }
                themes.SelectedItem = smart.Checked ? automatic : Config.Skin;
                void SetPercentage(SlimComboBox combo, double value)
                {
                    string manual = Math.Round(value * 100) + "%";
                    if (!combo.Items.Contains(manual)) combo.Items.Add(manual);
                    if (smart.Checked && !combo.Items.Contains(automatic)) combo.Items.Add(automatic);
                    if (!smart.Checked) combo.Items.Remove(automatic);
                    combo.SelectedItem = smart.Checked ? automatic : manual;
                }
                SetPercentage(opacity, Config.Opacity);
                SetPercentage(scale, Config.UIScale);
            }
            smart.CheckedChanged += (_, _) => { Config.SmartStyle = smart.Checked; UpdateStyle(); };
            RegisterRefresh(UpdateStyle);
            UpdateStyle();
            AddGroupToPage(appearance);

            var layout = new SlimSettingsGroup(LanguageManager.T("Menu.Automatic"));
            var direction = layout.AddComboIndex(this, "Editor.Direction",
                [LanguageManager.T("Menu.Vertical"), LanguageManager.T("Menu.Horizontal")],
                () => Config.AutoHorizontal ? 1 : 0, index => Config.AutoHorizontal = index == 1);
            var columns = new SlimComboBox();
            var columnRow = new SlimSettingsItem(LanguageManager.T("Editor.Columns"), columns);
            layout.AddItem(columnRow);
            columns.Inner.SelectionChangeCommitted += (_, _) =>
            {
                if (Config.AutoHorizontal) Config.HorizontalColumns = columns.SelectedIndex;
                else Config.VerticalColumns = columns.SelectedIndex + 1;
            };
            void UpdateColumns()
            {
                bool horizontal = Config.AutoHorizontal;
                columns.Inner.BeginUpdate();
                columns.Items.Clear();
                if (horizontal) columns.Items.Add(automatic);
                for (int col = 1; col <= (horizontal ? 12 : 4); col++) columns.Items.Add(col.ToString());
                columns.SelectedIndex = horizontal ? Config.HorizontalColumns : Config.VerticalColumns - 1;
                columns.Inner.EndUpdate();
                columnRow.Label.Text = columns.Inner.AccessibleName =
                    LanguageManager.T(horizontal ? "Editor.MaxColumns" : "Editor.Columns");
            }
            var width = layout.AddCombo(this, "Editor.ColumnWidth", PanelOptions.Widths.Select(w => w + " px"),
                () => Config.PanelWidth + " px", s => Config.PanelWidth = MetricUtils.ParseInt(s));
            var heights = new[] { 0, 2, 4, 6, 8, Config.BarHeight }.Distinct().Order().ToArray();
            var bars = layout.AddComboIndex(this, "Menu.BarHeight",
                heights.Select(h => h == 0 ? LanguageManager.T("Menu.Off") : $"{h} px"),
                () => Array.IndexOf(heights, Config.BarHeight), index => Config.BarHeight = heights[index]);
            var rows = layout.AddComboIndex(this, "Editor.Rows",
                [LanguageManager.T("Editor.SingleRow"), LanguageManager.T("Editor.DoubleRow")],
                () => Config.HorizontalSingleLine ? 0 : 1, index => Config.HorizontalSingleLine = index == 0);
            var gap = layout.AddInt(this, "Menu.TaskbarItemSpacing", "px", () => Config.HorizontalItemSpacing, v => Config.HorizontalItemSpacing = v);
            var inner = layout.AddInt(this, "Menu.TaskbarInnerSpacing", "px", () => Config.HorizontalInnerSpacing, v => Config.HorizontalInnerSpacing = v);
            var horizontalHeights = new[] { 0, 2, 4, 6, 8, Config.HorizontalBarHeight }.Distinct().Order().ToArray();
            var stripBars = layout.AddComboIndex(this, "Menu.BarHeight",
                horizontalHeights.Select(h => h == 0 ? LanguageManager.T("Menu.Off") : $"{h} px"),
                () => Array.IndexOf(horizontalHeights, Config.HorizontalBarHeight),
                index => Config.HorizontalBarHeight = horizontalHeights[index]);
            var layoutHost = AddGroupToPage(layout);
            void UpdateMode()
            {
                bool horizontal = direction.SelectedIndex == 1;
                layoutHost.Visible = mode.SelectedIndex == 0;
                width.Parent!.Visible = bars.Parent!.Visible = !horizontal;
                rows.Parent!.Visible = gap.Parent!.Visible = inner.Parent!.Visible = stripBars.Parent!.Visible = horizontal;
            }
            direction.Inner.SelectedIndexChanged += (_, _) => { UpdateColumns(); UpdateMode(); };
            UpdateColumns();
            mode.Inner.SelectedIndexChanged += (_, _) => UpdateMode();
            UpdateMode();

            var window = new SlimSettingsGroup(LanguageManager.T("Editor.WindowBehavior"));
            var top = window.AddToggle(this, "Menu.TopMost", () => Config.TopMost, v => Config.TopMost = v);
            window.AddToggle(this, "Editor.EdgeSnap", () => Config.SnapToEdges, v => Config.SnapToEdges = v);
            window.AddToggle(this, "Menu.AutoHide", () => Config.AutoHide, v => Config.AutoHide = v);
            window.AddToggle(this, "Menu.ClickThrough", () => Config.ClickThrough, v => Config.ClickThrough = v);
            window.AddToggle(this, "Menu.HideMainForm", () => Config.HideMainForm, v => Config.HideMainForm = v);
            window.AddToggle(this, "Menu.ClampToScreen", () => Config.ClampToScreen, v => Config.ClampToScreen = v);
            var modifier = new SlimComboBox { Width = UIUtils.S(164) };
            var button = new SlimComboBox { Width = UIUtils.S(100) };
            modifier.Inner.AccessibleName = LanguageManager.T("Editor.Modifier");
            button.Inner.AccessibleName = LanguageManager.T("Editor.Shortcut");
            modifier.Items.AddRange([LanguageManager.T("Menu.Off"), "Ctrl", "Alt", "Shift", "Ctrl + Shift",
                "Ctrl + Alt", "Alt + Shift", "Ctrl + Alt + Shift"]);
            foreach (Keys key in OverlayHotkey.Buttons)
                button.Items.Add(key is >= Keys.D0 and <= Keys.D9 ? ((int)key - (int)Keys.D0).ToString() : key.ToString());
            modifier.SelectedIndex = Math.Max(0, Array.IndexOf(OverlayHotkey.Modifiers, Config.OverlayHotkey & Keys.Modifiers));
            button.SelectedIndex = Math.Max(0, Array.IndexOf(OverlayHotkey.Buttons, Config.OverlayHotkey & Keys.KeyCode));
            void UpdateShortcut()
            {
                if (modifier.SelectedIndex < 0 || button.SelectedIndex < 0) return;
                button.Enabled = modifier.SelectedIndex > 0;
                Config.OverlayHotkey = button.Enabled
                    ? OverlayHotkey.Modifiers[modifier.SelectedIndex] | OverlayHotkey.Buttons[button.SelectedIndex] : Keys.None;
            }
            modifier.Inner.SelectedIndexChanged += (_, _) => UpdateShortcut();
            button.Inner.SelectedIndexChanged += (_, _) => UpdateShortcut();
            button.Enabled = modifier.SelectedIndex > 0;
            var shortcut = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            shortcut.Controls.AddRange([modifier, button]);
            window.AddAction(LanguageManager.T("Editor.Shortcut"), shortcut).Label.Font = UIFonts.Bold(9);
            AddGroupToPage(window);

            var advanced = new SlimSettingsGroup(LanguageManager.T("Editor.Advanced"));

            AddDoubleClick(advanced, false);
            var recovery = new[] { 0, 1, 2, 5, 10, Config.OverlayRecoverySeconds }.Distinct().Order().ToArray();
            var interval = advanced.AddComboIndex(this, "Menu.OverlayRecovery", recovery.Select(IntervalLabel),
                () => Array.IndexOf(recovery, Config.OverlayRecoverySeconds), i => Config.OverlayRecoverySeconds = recovery[i]);
            interval.Parent!.Visible = top.Checked;
            top.CheckedChanged += (_, _) => interval.Parent!.Visible = top.Checked;
            advanced.CollapseInitially();
            AddGroupToPage(advanced);
        }

        internal static string IntervalLabel(int seconds) => seconds == 0 ? LanguageManager.T("Menu.Off") : $"{seconds} s";
    }
}
