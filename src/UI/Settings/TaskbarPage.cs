using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Controls;

namespace SlimMonitor.src.UI.SettingsPage;

public class TaskbarPage : GroupedSettingsPage
{
    private bool _loadingFonts;
    private LiteComboBox _fonts = null!;

    protected override void BuildGroups()
    {
        var group = new LiteSettingsGroup(LanguageManager.T("Editor.PositionDisplay"));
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

        var custom = new LiteSettingsGroup(LanguageManager.T("Menu.TaskbarCustomLayout"));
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

        var colors = new LiteSettingsGroup(LanguageManager.T("Menu.TaskbarCustomColors"));
        var toggle = new LiteCheck(Config.TaskbarCustomStyle) { AccessibleName = LanguageManager.T("Menu.TaskbarCustomColors") };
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

        var advanced = new LiteSettingsGroup(LanguageManager.T("Editor.Advanced"));
        var screens = Screen.AllScreens;
        var names = screens.Select((screen, i) => $"{i+1}  {screen.Bounds.Width} × {screen.Bounds.Height}").Prepend(LanguageManager.T("Menu.Auto"));
        advanced.AddComboIndex(this, "Menu.TaskbarMonitor", names,
            () => Array.FindIndex(screens, s => s.DeviceName == Config.TaskbarMonitorDevice) + 1,
            i => Config.TaskbarMonitorDevice = i == 0 ? "" : screens[i-1].DeviceName);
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

    private void CreateColors(LiteSettingsGroup group)
    {
        var background = group.AddColor(this, "Menu.BackgroundColor", () => Config.TaskbarColorBg, v => Config.TaskbarColorBg = v);
        var tbResult = new LiteUnderlineInput("#000000", "", "", 65, null, HorizontalAlignment.Center);
        tbResult.Padding = UIUtils.S(new Padding(0, 5, 0, 1));
        tbResult.Inner.ReadOnly = true;
        var btnPick = new LiteButton("\uEF3C")
        {
            Font = new Font("Segoe MDL2 Assets", 10), AccessibleName = LanguageManager.T("Menu.ScreenColorPicker"),
            Size = UIUtils.S(new Size(25, 25)), BackColor = UIColors.MainBg, ForeColor = UIColors.TextSub, Margin = Padding.Empty
        };
        btnPick.Location = new Point(UIUtils.S(70), UIUtils.S(1));
        btnPick.Click += (s, e) => {
            using (Form f = new Form { FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, TopMost = true, Cursor = Cursors.Cross })
            {
                var bounds = Screen.FromControl(this).Bounds;
                f.StartPosition = FormStartPosition.Manual;
                f.Bounds = bounds;
                f.KeyPreview = true;
                f.KeyDown += (_, key) => { if (key.KeyCode == Keys.Escape) f.Close(); };
                using var bmp = new Bitmap(bounds.Width, bounds.Height);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(bounds.Location, Point.Empty, bmp.Size);
                f.BackgroundImage = bmp;
                f.MouseClick += (ms, me) => {
                    Color c = bmp.GetPixel(me.X, me.Y);
                    string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                    tbResult.Inner.Text = hex;
                    f.Close();
                    if (MessageBox.Show(string.Format("{0} {1}?", LanguageManager.T("Menu.ScreenColorPickerTip"), hex), "SlimMonitor", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    {
                        background.HexValue = hex;
                    }
                };
                f.ShowDialog();
            }
        };
        Panel toolCtrl = new Panel { Size = new Size(UIUtils.S(96), UIUtils.S(26)) };
        toolCtrl.Controls.Add(tbResult); toolCtrl.Controls.Add(btnPick);
        group.AddItem(new LiteSettingsItem(LanguageManager.T("Menu.ScreenColorPicker"), toolCtrl));
        group.AddColor(this, "Menu.LabelColor", () => Config.TaskbarColorLabel, v => Config.TaskbarColorLabel = v);
        group.AddColor(this, "Menu.ValueSafeColor", () => Config.TaskbarColorSafe, v => Config.TaskbarColorSafe = v);
        group.AddColor(this, "Menu.ValueWarnColor", () => Config.TaskbarColorWarn, v => Config.TaskbarColorWarn = v);
        group.AddColor(this, "Menu.ValueCritColor", () => Config.TaskbarColorCrit, v => Config.TaskbarColorCrit = v);
        group.AddHint(LanguageManager.T("Menu.TaskbarCustomTip"));
    }
}
