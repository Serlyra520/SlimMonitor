using System.Reflection;
using SlimMonitor;
using SlimMonitor.Core;
using SlimMonitor.Core.Actions;
using SlimMonitor.UI;
using SlimMonitor.UI.Controls;
using SlimMonitor.ThemeEditor;

internal static class FrontendTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine($"PASS {name}");
    }

    private static IEnumerable<Control> Children(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Children(c).Prepend(c));

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    public static void Run()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Control.CheckForIllegalCrossThreadCalls = true;
        LanguageManager.Load("zh");
        var live = new Settings { Language = "zh", Skin = "星云", SmartStyle = false };
        live.InitDefaultItems();
        var theme = ThemeManager.Load(live.Skin);
        using var settings = new SettingsForm(live, null!, null!) { Opacity = 0 };
        settings.Show();
        var draft = Field<Settings>(settings, "_draftCfg");
        void Switch(string key)
        {
            settings.SwitchPage(key);
            Application.DoEvents();
        }
        var smart = Children(settings).OfType<SlimCheck>().Single(c => c.AccessibleName == "智能调整样式");
        var opacity = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "透明度");
        var manual = opacity.Text;
        var scale = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == LanguageManager.T("Menu.Scale"));
        var manualScale = scale.Text;
        var themeBox = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "主题");
        var editTheme = Children(settings).OfType<Button>().Single(c => c.Text == "主题编辑器");
        Check(ThemeManager.Presets.Length == 8 && ThemeManager.Presets.All(name => themeBox.Items.Contains(name)), "eight Chinese presets");
        smart.Checked = true;
        Check(!scale.Enabled && scale.Text == "自动模式", "automatic scale");
        Check(!themeBox.Enabled && !editTheme.Enabled && themeBox.Text == "自动模式" && draft.Skin == "星云",
            "smart style locks manual theme and editor");
        Check(draft.SmartStyle && !live.SmartStyle && !opacity.Enabled && opacity.Text == "自动模式", "style draft and automatic opacity");
        Switch("Taskbar");
        var colorToggle = Children(settings).OfType<SlimCheck>().Single(c => c.AccessibleName == LanguageManager.T("Menu.TaskbarCustomColors"));
        Check(!colorToggle.Enabled, "smart taskbar colors");
        Switch("MainPanel");
        smart.Checked = false;
        Check(scale.Enabled && scale.Text == manualScale, "manual scale restored");
        Check(themeBox.Enabled && editTheme.Enabled && themeBox.Text == "星云", "manual theme restored");
        Check(!draft.SmartStyle && opacity.Enabled && opacity.Text == manual, "manual opacity restored");
        Switch("Taskbar");
        Check(colorToggle.Enabled, "manual taskbar colors restored");
        Switch("Canvas");
        var page = Children(settings).Single(c => c.GetType().Name == "CanvasPage");
        var area = Field<Panel>(page, "_surface");
        var snap = Field<CheckBox>(page, "_snap");
        var caption = snap.Parent!.Controls.OfType<Label>().Single();
        Check(snap.Text.Length == 0 && caption.Text == "网格吸附" && !snap.Bounds.IntersectsWith(caption.Bounds),
            "separate switch and caption");
        var click = typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!;
        click.Invoke(caption, [EventArgs.Empty]);
        Check(!draft.Canvas.Snap, "caption toggles once");
        click.Invoke(caption, [EventArgs.Empty]);
        var item = draft.Canvas.Items[0];
        var before = item.Bounds;
        var method = page.GetType().GetMethod("BoundsOf", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Rectangle PixelBounds() => (Rectangle)method.Invoke(page, [item])!;
        void Mouse(string action, int x, int y) =>
            typeof(Control).GetMethod(action, BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(area, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
        void Drag(int x, int y)
        {
            Mouse("OnMouseDown", x, y);
            Mouse("OnMouseMove", x + UIUtils.S(8), y + UIUtils.S(8));
            Mouse("OnMouseUp", x + UIUtils.S(8), y + UIUtils.S(8));
        }
        Drag(PixelBounds().X + 10, PixelBounds().Y + 10);
        Check(item.Bounds.X == before.X + 8 && item.Bounds.Y == before.Y + 8, "DPI drag");
        Drag(PixelBounds().Right - 1, PixelBounds().Bottom - 1);
        Check(item.Bounds.Width == before.Width + 8, "handle resize");
        Field<TextBox>(page, "_name").Text = "自定义";
        Field<ComboBox>(page, "_style").SelectedIndex = (int)CanvasStyle.Value;
        Field<CheckBox>(page, "_use").Checked = true;
        Switch("MainPanel");
        var mode = Children(settings).OfType<ComboBox>().Single(c => c.Items.Contains("自由布局"));
        Check(mode.Items.Count == 2 && mode.SelectedIndex == 1 && draft.CanvasActive, "canvas mode sync");
        mode.SelectedIndex = 0;
        Check(!draft.CanvasActive && draft.Canvas.Items[0].Label == "自定义", "automatic mode preserves canvas");
        mode.SelectedIndex = 1;
        Switch("Canvas");
        Check(Field<ComboBox>(page, "_style").SelectedIndex == (int)CanvasStyle.Value, "style preserved");
        var presets = Field<SlimComboBox>(page, "_presets");
        using (var timer = new System.Windows.Forms.Timer { Interval = 90 })
        {
            timer.Tick += (_, _) =>
            {
                if (Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "预设名称") is not Form dialog) return;
                timer.Stop();
                dialog.Controls.OfType<TextBox>().Single().Text = "游戏";
                dialog.AcceptButton!.PerformClick();
            };
            timer.Start();
            Children(settings).OfType<Button>().Single(b => b.Visible && b.Text == "另存为").PerformClick();
        }
        Check(draft.ActivePreset == "游戏" && !ReferenceEquals(draft.Canvas.Items[0], item) && draft.Canvas.Items[0].Bounds == item.Bounds,
            "duplicate layout preset");
        Field<TextBox>(page, "_name").Text = "游戏负载";
        presets.SelectedIndex = 0;
        Check(draft.Canvas.Items[0].Label == "自定义", "original layout remains independent");
        presets.SelectedIndex = 1;
        Check(draft.Canvas.Items[0].Label == "游戏负载" && draft.DeepClone().ActivePreset == "游戏", "restore named preset");
        var source = Field<ComboBox>(page, "_source");
        source.SelectedIndex = draft.MonitorItems.FindIndex(m => m.Key == "CPU.Fan");
        Children(page).OfType<Button>().Single(b => b.Text == "添加指标").PerformClick();
        Check(draft.IsAnyEnabled("CPU.Fan") && !live.IsAnyEnabled("CPU.Fan"), "isolated canvas sensor");
        var copy = draft.DeepClone();
        Check(copy.Canvas.Items[0].Bounds == item.Bounds && copy.CanvasActive, "JSON round trip");
        SettingsChanger.Merge(copy, draft);
        Field<Button>(page, "_remove").PerformClick();
        Check(!draft.IsAnyEnabled("CPU.Fan") && copy.IsAnyEnabled("CPU.Fan"), "applied layout independent of subsequent edits");
        MetricPicker OpenLibrary()
        {
            Children(settings).OfType<Button>().Single(b => b.Visible && b.Text == "指标库").PerformClick();
            Application.DoEvents();
            var picker = Children(settings).OfType<MetricPicker>().Single();
            Check(picker.Visible && picker.Bounds == settings.ClientRectangle && picker.FindForm() == settings &&
                settings.Enabled && Children(picker).OfType<ListView>().Single().Items.Count > 0, "library visible inside settings");
            return picker;
        }
        void Pick(string kind)
        {
            var picker = OpenLibrary();
            var list = Children(picker).OfType<ListView>().Single();
            list.Items.Cast<ListViewItem>().First(i => i.Tag is ExtraMetric m && m.Kind == kind).Checked = true;
            Field<Button>(picker, "_confirm").PerformClick();
            Check(picker.IsDisposed && settings.Visible && settings.AcceptButton != null, "return from library");
        }
        var cancelled = OpenLibrary();
        Children(cancelled).OfType<Button>().Single(b => b.Text == "取消").PerformClick();
        Check(cancelled.IsDisposed && settings.Visible && settings.CancelButton != null, "cancel picker without closing settings");
        var asyncPicker = OpenLibrary();
        Children(asyncPicker).OfType<SlimButton>().Single(b => Equals(b.Tag, "Network")).PerformClick();
        Field<TextBox>(asyncPicker, "_address").Text = "127.0.0.1";
        Children(asyncPicker).OfType<SlimButton>().Single(b => Equals(b.Tag, "Sensors")).PerformClick();
        Children(asyncPicker).OfType<SlimButton>().Single(b => Equals(b.Tag, "System")).PerformClick();
        asyncPicker.Cancel();
        Application.DoEvents();
        Check(asyncPicker.IsDisposed && settings.Visible, "close during background query and reopen");
        Pick("Available");
        Check(draft.Canvas.Items.Last().Key == "EXT.Available/", "library to canvas");
        Switch("Monitor");
        Pick("Commit");
        var grid = Children(settings).OfType<DataGridView>().Single(c => c.Visible);
        Check(grid.CellBorderStyle == DataGridViewCellBorderStyle.None, "no native grid borders");
        // 在原生控件完成绘制后检查单元格交界处，避免鼠标或焦点留下深色残线。
        void VerifyEdges(string name)
        {
            Application.DoEvents();
            using var bitmap = new Bitmap(grid.Width, grid.Height);
            grid.DrawToBitmap(bitmap, grid.ClientRectangle);
            int dark = 0;
            for (int col = 1; col < grid.ColumnCount; col++)
            {
                int x = grid.GetCellDisplayRectangle(col, grid.FirstDisplayedScrollingRowIndex, false).Left;
                for (int y = grid.ColumnHeadersHeight + 2; y < grid.Height - 2; y++)
                    for (int i = x - 1; i <= x; i++)
                        if (bitmap.GetPixel(i, y).GetBrightness() < .65) dark++;
            }
            Check(dark == 0, name);
        }
        VerifyEdges("clean initial column edges");
        grid.CurrentCell = grid[1, 2];
        VerifyEdges("clean edges while editing");
        grid.EndEdit();
        grid.CurrentCell = grid[3, 3];
        grid.FirstDisplayedScrollingRowIndex = 3;
        VerifyEdges("clean edges after focus and scroll");
        grid.FirstDisplayedScrollingRowIndex = 0;
        var panel = grid.Parent!;
        var first = draft.MonitorItems.MinBy(m => m.SortIndex)!;
        var group = draft.MonitorItems.Where(m => m.UIGroup == first.UIGroup).ToList();
        void Edit(int column, int row, string text)
        {
            grid.CurrentCell = grid[column, row];
            if (!grid.IsCurrentCellInEditMode) grid.BeginEdit(false);
            ((TextBox)grid.EditingControl!).Text = text;
            grid.EndEdit();
        }
        void ClickCell(int column, int row) =>
            typeof(DataGridView).GetMethod("OnCellClick", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(grid, [new DataGridViewCellEventArgs(column, row)]);
        int fpsRow = Enumerable.Range(0, grid.RowCount).Single(i => grid[0, i].Value?.ToString() == "实时帧率");
        Edit(2, fpsRow, " fps");
        ClickCell(7, fpsRow);
        ClickCell(7, fpsRow);
        var applied = live.DeepClone();
        SettingsChanger.Merge(applied, draft);
        var fpsConfig = applied.DeepClone().MonitorItems.Single(m => m.Key == "FPS");
        var fps = new MetricItem { Key = "FPS", BoundConfig = fpsConfig, DisplayValue = 144, Value = 144 };
        Check(fpsConfig.HidePanelUnit && fpsConfig.UnitPanel == " fps" && fps.GetFormattedText(false) == "144",
            "unit button preserves custom suffix on both desktop layouts");
        Check(fps.GetFormattedText(true) == "144F", "independent taskbar FPS unit");
        fpsConfig.HidePanelUnit = false;
        Check(fps.GetFormattedText(false) == "144 fps", "restoring a hidden unit retains custom text");
        fpsConfig.UnitPanel = null;
        Check(fps.GetFormattedText(false) == "144 FPS", "empty input restores panel default");
        fpsConfig.HideTaskbarUnit = true;
        Check(fps.GetFormattedText(false) == "144 FPS" && fps.GetFormattedText(true) == "144", "taskbar unit cannot hide overlay FPS");
        fpsConfig.UnitPanel = " Hz";
        Check(fps.GetFormattedText(false) == "144 Hz" && fps.GetFormattedText(true) == "144", "explicit overlay unit overrides compact fallback");
        grid.FirstDisplayedScrollingRowIndex = 0;
        Edit(1, 0, "概览");
        Edit(1, 1, "设备名");
        ClickCell(6, 1);
        ClickCell(7, 1);
        ClickCell(6, 0);
        Check(first.HidePanelLabel && !first.HideTaskbarLabel && draft.HiddenGroupTitles.Contains(first.UIGroup), "label and group buttons");
        var titles = Field<SlimButton>(panel, "_titles");
        titles.PerformClick();
        Check(draft.MonitorItems.All(m => draft.HiddenGroupTitles.Contains(m.UIGroup)), "hide all group titles");
        titles.PerformClick();
        Check(draft.HiddenGroupTitles.Count == 0, "restore group titles");
        Edit(2, 1, " ");
        Check(first.UserLabel == "设备名" && first.HidePanelUnit && first.UnitPanel == null && draft.GroupAliases[first.UIGroup] == "概览",
            "edit group, label and hidden unit");
        ClickCell(3, 0);
        Check(group.All(m => m.VisibleInPanel), "enable group");
        ClickCell(5, 1);
        Check(group.OrderBy(m => m.SortIndex).ElementAt(1) == first, "reorder inside group");
        ClickCell(5, 0);
        Check(draft.MonitorItems.MinBy(m => m.SortIndex)!.UIGroup != first.UIGroup, "reorder groups");
        Field<Button>(panel, "_barTab").PerformClick();
        VerifyEdges("clean taskbar column edges");
        int barFps = Enumerable.Range(0, grid.RowCount).Single(i => grid[0, i].Value?.ToString() == "实时帧率");
        ClickCell(7, barFps);
        SettingsChanger.Merge(applied, draft);
        fps.BoundConfig = applied.DeepClone().MonitorItems.Single(m => m.Key == "FPS");
        Check(fps.GetFormattedText(true) == "144", "button hides FPS in taskbar after apply and reload");
        grid.FirstDisplayedScrollingRowIndex = 0;
        Field<SlimCheck>(panel, "_onlyVisible").Checked = true;
        int shown = draft.MonitorItems.Count(m => m.VisibleInTaskbar);
        Check(grid.RowCount == shown && shown > 1, "taskbar visibility filter");
        Edit(1, 0, "负载");
        ClickCell(5, 0);
        Check(grid[1, 1].Value?.ToString() == "负载", "filtered taskbar order and alias");
        ClickCell(3, 1);
        Check(grid.RowCount == shown - 1 && draft.MonitorItems.Single(m => m.TaskbarLabel == "负载").VisibleInTaskbar == false,
            "filtered toggle hides row");
        Field<Button>(panel, "_panelTab").PerformClick();
        Check(grid.RowCount > draft.MonitorItems.Count && first.UserLabel == "设备名" &&
            live.MonitorItems.All(m => m.UserLabel != "设备名") && !live.GroupAliases.ContainsKey(first.UIGroup),
            "tab changes keep edits in draft");
        Switch("Threshold");
        Check(draft.MonitorItems.Any(m => m.Key == "EXT.Commit/" && m.VisibleInPanel), "library to automatic panel");
        Switch("Canvas");
        Check(draft.Canvas.Items.Last().Key == "EXT.Available/", "both layouts retain independent data");
        Switch("Threshold");
        Switch("Taskbar");
        var style = Children(settings).OfType<ComboBox>().Single(c => c.Items.Contains("自定义"));
        var fonts = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "字体");
        Check(!fonts.Visible, "preset hides manual font controls");
        style.SelectedIndex = 2;
        Check(draft.TaskbarCustomLayout && fonts.Visible, "custom preset reveals font controls");
        style.SelectedIndex = 1;
        Check(!draft.TaskbarCustomLayout && draft.TaskbarPresetStyle == 0 && !fonts.Visible, "preset restores compact layout");
        Switch("System");
        var language = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "语言");
        Check(language.Items.Cast<string>().SequenceEqual(new[] { "简体中文", "English" }), "only Simplified Chinese and English");
        language.SelectedIndex = 1;
        Check(draft.Language == "en" && live.Language == "zh", "language changes stay in draft");
        language.SelectedIndex = 0;
        var tools = new[] { "HardwareInfo", "Traffic", "About" };
        Check(!Children(settings).OfType<Button>().Any(b => b.Visible && b.Text is "打开任务管理器" or "重启软件"),
            "removed task manager and restart tools");
        Check(tools.All(k => Children(settings).OfType<Button>().Any(b => b.Visible && b.Text == LanguageManager.T("Menu." + k))),
            "system tools accessible from settings");
        Children(settings).OfType<SlimCheck>().Single(c => c.AccessibleName == "监控日志").Checked = true;
        Check(Children(settings).OfType<NumericUpDown>().Count(n => n.Visible) == 3 && draft.LogEnabled, "log options");
        var expand = Children(settings).OfType<Button>().Where(b => b.Visible && b.Text == "展开").ToArray();
        foreach (var button in expand) button.PerformClick();
        Application.DoEvents();
        var powerLimit = Children(settings).OfType<SlimNumberInput>().Single(c =>
            c.Visible && c.AccessibleName == LanguageManager.T("Items.CPU.Power")).Inner;
        Check(powerLimit.Text == "" && powerLimit.PlaceholderText == "65", "automatic limit shown as placeholder");
        powerLimit.Text = "120";
        Check(draft.ManualLimits["CPU.Power"] == 120 && live.ManualLimits.Count == 0, "fixed limit stays in draft");
        powerLimit.Clear();
        Check(!draft.ManualLimits.ContainsKey("CPU.Power"), "blank returns to automatic calibration");
        int fields = Children(settings).OfType<ComboBox>().Count(c => c.Visible);
        Check(expand.Length == 2 && fields >= 10, "lazy hardware groups open");
        foreach (var button in expand) { button.PerformClick(); button.PerformClick(); }
        Check(fields == Children(settings).OfType<ComboBox>().Count(c => c.Visible), "reopen without duplicate controls");
        Switch("MainPanel");
        mode.SelectedIndex = 0;
        var direction = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "排列方向");
        direction.SelectedIndex = 1;
        Check(!Children(settings).Any(c => c.AccessibleName == "按任务栏顺序排列"), "no taskbar link in automatic layout");
        var horizontal = Children(settings).OfType<ComboBox>().Single(c => c.AccessibleName == "每列行数");
        Check(horizontal.Visible && !Children(settings).OfType<ComboBox>().Single(c=>c.Items.Contains("240 px")).Visible, "mode filtering");
        mode.SelectedIndex = 1;
        Check(!horizontal.Visible && !direction.Visible && !draft.HorizontalMode, "free layout hides auto options");
        mode.SelectedIndex = 0;
        Check(draft.HorizontalMode && horizontal.Visible, "horizontal orientation restored");
        direction.SelectedIndex = 0;
        Check(!horizontal.Visible && !draft.HorizontalMode, "vertical controls restored");
        using (var menu = MenuManager.Build(null!, live, null, "Taskbar"))
        {
            menu.Show(new Point(60,60));
            Check(menu.Items.OfType<ToolStripMenuItem>().Count() == 6 && menu.Items[0].Font.Bold,
                "compact menu and emphasized text");
            var display = menu.Items.OfType<ToolStripMenuItem>().Single(m => m.Text == "显示模式");
            Check(display.DropDownItems.Cast<ToolStripItem>().TakeWhile(m => m is not ToolStripSeparator)
                .Select(m => m.Text).SequenceEqual(new[] { "自动布局", "自由布局" }), "two desktop modes");
            Check(display.DropDownItems.OfType<ToolStripMenuItem>().Count(m => m.Text == "智能调整样式") == 1,
                "one smart style menu entry");
            var sub = menu.Items.OfType<ToolStripMenuItem>().Single(m => m.Text == "监控项");
            sub.ShowDropDown();
            Application.DoEvents();
            Check(sub.DropDown.Left <= menu.Right + 1 && sub.DropDownItems.OfType<ToolStripMenuItem>().All(m => m.HasDropDownItems),
                "contiguous taskbar menu and metric groups");
            menu.Close();
        }
        settings.Close();
        Check(live.Canvas.Items[0].Bounds == before && !live.UseCanvas, "cancel keeps live layout");
        using (var direct = new SettingsForm(live, null!, null!, "Taskbar") { Opacity = 0 })
        {
            direct.Show();
            Check(Children(direct).Any(c => c.GetType().Name == "TaskbarPage" && c.Visible)
                && !Children(direct).Any(c => c.GetType().Name == "MainPanelPage"), "direct taskbar settings");
        }
        foreach (bool initial in new[] { true, false })
        {
            var runtime = new Settings { LogEnabled = initial };
            runtime.InitDefaultItems();
            using var dialog = new SettingsForm(runtime, null!, null!, "System");
            var logDraft = Field<Settings>(dialog, "_draftCfg");
            runtime.LogEnabled = !initial;
            dialog.MergeDraft();
            Check(runtime.LogEnabled == !initial && logDraft.LogEnabled == !initial, $"live recording change from {initial}");
            logDraft.LogEnabled = initial;
            dialog.MergeDraft();
            Check(runtime.LogEnabled == initial, $"settings recording change to {initial}");
        }
        using var editor = new ThemeEditorForm(live, _ => { }) { Opacity = 0 };
        editor.Show();
        var save = Children(editor).OfType<Button>().Single(b => b.Text == "保存并使用");
        Check(save.Parent!.ClientRectangle.Contains(save.Bounds), "save action fits");
        var themes = Field<SlimComboBox>(editor, "_themes");
        editor.GetType().GetMethod("LoadTheme", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, ["松墨"]);
        var dark = editor.BackColor;
        foreach (string tab in new[] { "字体", "布局", "颜色" })
            Children(editor).OfType<Button>().Single(b => b.Text == tab).PerformClick();
        Check(themes.SelectedItem is "松墨" && dark == UIColors.MainBg && ReferenceEquals(ThemeManager.Current, theme),
            "monitor theme isolated");
        editor.Close();
    }
}
