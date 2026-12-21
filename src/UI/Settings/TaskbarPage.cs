using SlimMonitor.Core;
using SlimMonitor.UI.Controls;

namespace SlimMonitor.UI.SettingsPage;

public class TaskbarPage : GroupedSettingsPage
{
    private bool _loadingFonts;
    private SlimComboBox _fonts = null!;

    protected override void BuildGroups()
    {
        var group = new SlimSettingsGroup(LanguageManager.T("Editor.PositionDisplay"));
        group.AddToggle(this, "Menu.TaskbarShow", () => Config.ShowTaskbar, v => Config.ShowTaskbar = v);
        group.AddToggle(this, "Menu.TaskbarSingleLine", () => Config.TaskbarSingleLine, v => Config.TaskbarSingleLine = v);
        var style = group.AddComboIndex(this, "Menu.TaskbarStyle",
            [LanguageManager.T("Menu.TaskbarStyleBold"), LanguageManager.T("Menu.TaskbarStyleRegular"), LanguageManager.T("Editor.Custom")],
            () => Config.TaskbarCustomLayout ? 2 : Config.TaskbarPresetStyle == 0 ? 1 : 0,
            index =>
            {
                Config.TaskbarCustomLayout = index == 2;
                if (!Config.TaskbarCustomLayout) Config.TaskbarPresetStyle = 1 - index;
            });
        group.AddComboIndex(this, "Menu.TaskbarAlign",
            [LanguageManager.T("Menu.TaskbarAlignRight"), LanguageManager.T("Menu.TaskbarAlignLeft")],
            () => Config.TaskbarAlignLeft ? 1 : 0, i => Config.TaskbarAlignLeft = i == 1);
        group.AddToggle(this, "Menu.TaskbarHoverShowAll", () => Config.TaskbarHoverShowAll, v => Config.TaskbarHoverShowAll = v);
        group.AddToggle(this, "Menu.ClickThrough", () => Config.TaskbarClickThrough, v => Config.TaskbarClickThrough = v);
        AddGroupToPage(group);

        var custom = new SlimSettingsGroup(LanguageManager.T("Menu.TaskbarCustomLayout"));
        _fonts = custom.AddCombo(this, "Menu.TaskbarFont", [Config.TaskbarFontFamily],
            () => Config.TaskbarFontFamily, v => Config.TaskbarFontFamily = v);
        custom.AddToggle(this, "Menu.TaskbarFontBold", () => Config.TaskbarFontBold, v => Config.TaskbarFontBold = v);
        custom.AddDouble(this, "Menu.TaskbarFontSize", "pt", () => Config.TaskbarFontSize,
            v => { if (v > 0 && double.IsFinite(v)) Config.TaskbarFontSize = (float)v; });
        custom.AddInt(this, "Menu.TaskbarVerticalPadding", "px", () => Config.TaskbarVerticalPadding, v => Config.TaskbarVerticalPadding = v);
        custom.AddInt(this, "Menu.TaskbarItemSpacing", "px", () => Config.TaskbarItemSpacing, v => Config.TaskbarItemSpacing = v);
        custom.AddInt(this, "Menu.TaskbarInnerSpacing", "px", () => Config.TaskbarInnerSpacing, v => Config.TaskbarInnerSpacing = v);
        var customHost = AddGroupToPage(custom);
        void UpdateStyle()
        {
            customHost.Visible = Config.TaskbarCustomLayout;
            if (Config.TaskbarCustomLayout && IsHandleCreated) PopulateFonts();
        }
        Load += (_, _) => UpdateStyle();
        style.Inner.SelectedIndexChanged += (_, _) => UpdateStyle();
        UpdateStyle();

        var colors = new SlimSettingsGroup(LanguageManager.T("Menu.TaskbarCustomColors"));
        var toggle = new SlimCheck(Config.TaskbarCustomStyle) { AccessibleName = LanguageManager.T("Menu.TaskbarCustomColors") };
        colors.AddHeaderAction(toggle);
        void UpdateColors()
        {
            toggle.Enabled = !Config.SmartStyle;
            colors.ShowFields(!Config.SmartStyle && toggle.Checked);
        }
        RegisterRefresh(UpdateColors);
        UpdateColors();
        toggle.CheckedChanged += (_, _) =>
        {
            Config.TaskbarCustomStyle = toggle.Checked;
            UpdateColors();
        };
        CreateColors(colors);
        AddGroupToPage(colors);

        var advanced = new SlimSettingsGroup(LanguageManager.T("Editor.Advanced"));
        var display = advanced.AddComboPair(this, LanguageManager.T("Menu.TaskbarMonitor"),
            [(LanguageManager.T("Menu.Auto"), "")], () => Config.TaskbarMonitorDevice,
            device => Config.TaskbarMonitorDevice = device);
        void RefreshScreens()
        {
            display.Inner.BeginUpdate();
            display.Items.Clear();
            display.AddItem(LanguageManager.T("Menu.Auto"), "");
            int index = 0;
            foreach (var screen in Screen.AllScreens)
                display.AddItem($"{++index}  {screen.Bounds.Width} × {screen.Bounds.Height}", screen.DeviceName);
            display.SelectValue(Config.TaskbarMonitorDevice);
            display.Inner.EndUpdate();
        }
        display.Inner.DropDown += (_, _) => RefreshScreens();
        RefreshScreens();
        advanced.AddInt(this, "Menu.TaskbarOffset", "px", () => Config.TaskbarManualOffset, v => Config.TaskbarManualOffset = v);
        AddDoubleClick(advanced, true);
        advanced.AddHint(LanguageManager.T("Menu.TaskbarAlignTip"));
        advanced.CollapseInitially();
        AddGroupToPage(advanced);
    }

    private async void PopulateFonts()
    {
        if (_loadingFonts || _fonts.Items.Count > 1) return;
        _loadingFonts = true;
        try
        {
            var fonts = await Task.Run(() => FontFamily.Families.Select(f => { using (f) return f.Name; }).ToArray());
            this.PostToUi(() => _fonts.Items.AddRange(fonts.Where(n => n != Config.TaskbarFontFamily).ToArray()));
        }
        catch (System.Runtime.InteropServices.ExternalException ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally { this.PostToUi(() => _loadingFonts = false); }
    }

    private void CreateColors(SlimSettingsGroup group)
    {
        var background = group.AddColor(this, "Menu.BackgroundColor", () => Config.TaskbarColorBg, v => Config.TaskbarColorBg = v);
        var tbResult = new SlimUnderlineInput("#000000", "", "", 65, null, HorizontalAlignment.Center);
        tbResult.Padding = UIUtils.S(new Padding(0, 5, 0, 1));
        tbResult.Inner.ReadOnly = true;
        var btnPick = new SlimButton("\uEF3C")
        {
            Font = new Font("Segoe MDL2 Assets", 10), AccessibleName = LanguageManager.T("Menu.ScreenColorPicker"),
            Size = UIUtils.S(new Size(25, 25)), BackColor = UIColors.MainBg, ForeColor = UIColors.TextSub, Margin = Padding.Empty
        };
        btnPick.Location = new Point(UIUtils.S(70), UIUtils.S(1));
        btnPick.Click += (s, e) => {
            using (Form f = new Form { FormBorderStyle = FormBorderStyle.None, TopMost = true, Cursor = Cursors.Cross })
            {
                var bounds = SystemInformation.VirtualScreen;
                f.StartPosition = FormStartPosition.Manual;
                f.Bounds = bounds;
                f.KeyPreview = true;
                f.KeyDown += (_, key) => { if (key.KeyCode == Keys.Escape) f.Close(); };
                using var bmp = new Bitmap(bounds.Width, bounds.Height);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(bounds.Location, Point.Empty, bmp.Size);
                f.BackgroundImage = bmp;
                f.MouseClick += (ms, me) => {
                    Point sample = f.PointToScreen(me.Location);
                    int x = Math.Clamp(sample.X - bounds.Left, 0, bmp.Width - 1);
                    int y = Math.Clamp(sample.Y - bounds.Top, 0, bmp.Height - 1);
                    Color c = bmp.GetPixel(x, y);
                    string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                    tbResult.Inner.Text = hex;
                    f.Close();
                    if (MessageBox.Show(this, string.Format("{0} {1}?", LanguageManager.T("Menu.ScreenColorPickerTip"), hex), "SlimMonitor", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    {
                        background.HexValue = hex;
                    }
                };
                f.ShowDialog(this);
            }
        };
        Panel toolCtrl = new Panel { Size = new Size(UIUtils.S(96), UIUtils.S(26)) };
        toolCtrl.Controls.Add(tbResult); toolCtrl.Controls.Add(btnPick);
        group.AddItem(new SlimSettingsItem(LanguageManager.T("Menu.ScreenColorPicker"), toolCtrl));
        group.AddColor(this, "Menu.LabelColor", () => Config.TaskbarColorLabel, v => Config.TaskbarColorLabel = v);
        group.AddColor(this, "Menu.ValueSafeColor", () => Config.TaskbarColorSafe, v => Config.TaskbarColorSafe = v);
        group.AddColor(this, "Menu.ValueWarnColor", () => Config.TaskbarColorWarn, v => Config.TaskbarColorWarn = v);
        group.AddColor(this, "Menu.ValueCritColor", () => Config.TaskbarColorCrit, v => Config.TaskbarColorCrit = v);
        group.AddHint(LanguageManager.T("Menu.TaskbarCustomTip"));
    }
}
