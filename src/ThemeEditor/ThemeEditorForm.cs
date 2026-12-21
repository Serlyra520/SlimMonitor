using SlimMonitor.Core;
using SlimMonitor.UI.Controls;
using static SlimMonitor.Core.UIUtils;

namespace SlimMonitor.ThemeEditor;

public sealed class ThemeEditorForm : Form
{
    private readonly Settings _cfg;
    private readonly Action<string> _apply;
    private readonly ThemePreviewControl _preview;
    private readonly SlimComboBox _themes = new();
    private readonly Panel _fields = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
    private readonly List<SlimButton> _tabs = new();
    private readonly SlimCheck _canvas;
    private Theme _theme = new();
    private int _tab;
    private string _name = "";
    private bool _dirty;


    public ThemeEditorForm(Settings cfg, Action<string> apply)
    {
        _cfg = cfg;
        _apply = apply;
        Text = LanguageManager.T("Menu.ThemeEditor");
        Font = UIFonts.Regular(9);
        ForeColor = UIColors.TextMain;
        BackColor = UIColors.MainBg;
        MinimumSize = S(new Size(790, 500));
        Size = S(new Size(930, 680));
        StartPosition = FormStartPosition.CenterScreen;
        Padding = S(new Padding(20, 16, 20, 14));
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(52), WrapContents = false };
        _themes.Width = S(220);
        _themes.AccessibleName = LanguageManager.T("Menu.Theme");
        _themes.Inner.SelectionChangeCommitted += (_, _) =>
        {
            if (ConfirmDiscard()) LoadTheme(_themes.Inner.Text);
            else _themes.SelectedItem = _name;
        };
        top.Controls.Add(_themes);
        void ActionButton(string title, Action click)
        {
            var button = new SlimButton(title);
            button.Click += (_, _) => Run(click);
            top.Controls.Add(button);
        }
        ActionButton(LanguageManager.T("Editor.New"), () => NameTheme(false, false));
        ActionButton(LanguageManager.T("Editor.Duplicate"), () => NameTheme(true, false));
        ActionButton(LanguageManager.T("Editor.Rename"), () => NameTheme(false, true));
        ActionButton(LanguageManager.T("Editor.Delete"), DeleteTheme);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(56) };
        _canvas = new SlimCheck(cfg.CanvasActive);
        var previewToggle = _canvas.WithCaption(LanguageManager.T("Editor.PreviewCanvas"));
        previewToggle.Location = new Point(0, S(17));
        _canvas.CheckedChanged += (_, _) => Preview();
        bottom.Controls.Add(previewToggle);
        var save = new SlimButton(LanguageManager.T("Editor.Save"));
        var use = new SlimButton(LanguageManager.T("Editor.SaveAndUse"), true);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Right, Padding = S(new Padding(0,14,0,0)) };
        actions.Controls.AddRange([save, use]);
        bottom.Controls.Add(actions);
        save.Click += (_, _) => Run(SaveTheme);
        use.Click += (_, _) => Run(() => { SaveTheme(); if (!_dirty) { _apply(_name); Close(); } });
        var inspector = new Panel { Dock = DockStyle.Left, Width = S(384), Padding = S(new Padding(0,0,18,0)) };
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(52), WrapContents = false };
        foreach (string title in new[] { LanguageManager.T("Editor.Colors"), LanguageManager.T("Editor.Fonts"), LanguageManager.T("Editor.Layout") })
        {
            var b = new SlimButton(title);
            b.Click += (_, _) => { _tab = _tabs.IndexOf(b); BuildFields(); };
            tabs.Controls.Add(b);
            _tabs.Add(b);
        }
        inspector.Controls.Add(_fields);
        inspector.Controls.Add(tabs);
        _preview = new ThemePreviewControl(cfg) { Dock = DockStyle.Fill };
        Controls.AddRange([_preview, inspector, top, bottom]);
        LoadTheme(cfg.Skin);
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = !ConfirmDiscard(); };
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private bool ConfirmDiscard() => !_dirty || MessageBox.Show(this, LanguageManager.T("Editor.ConfirmDiscard"),
        Text, MessageBoxButtons.YesNo) == DialogResult.Yes;

    private void LoadTheme(string name)
    {
        var names = ThemeFileService.ListThemes();
        if (!names.Contains(name)) name = ThemeManager.DefaultName;
        _themes.Items.Clear();
        _themes.Items.AddRange(names.ToArray());
        try
        {
            var theme = ThemeFileService.LoadTheme(name);
            _theme.DisposeFonts();
            _theme = theme;
            _name = name;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text);
            _themes.SelectedItem = _name;
            return;
        }
        _themes.SelectedItem = _name;
        Text = LanguageManager.T("Menu.ThemeEditor");
        BuildFields();
        Preview();
        _dirty = false;
    }

    private void Preview() => _preview.SetTheme(_theme, _canvas.Checked);
    private void Changed()
    {
        Text = LanguageManager.T("Menu.ThemeEditor") + " *";
        _dirty = true;
        Preview();
    }

    private void BuildFields()
    {
        foreach (var tab in _tabs)
        {
            bool selected = tab == _tabs[_tab];
            tab.BackColor = selected ? UIColors.NavSelected : UIColors.MainBg;
            tab.ForeColor = selected ? UIColors.Primary : UIColors.TextSub;
        }
        _fields.SuspendLayout();
        while (_fields.Controls.Count != 0) _fields.Controls[0].Dispose();
        _fields.AutoScrollPosition = Point.Empty;
        int y = S(8);
        void Add(string label, Control control)
        {
            control.AccessibleName = label;
            _fields.Controls.Add(new Label { Text = label, AutoEllipsis = true, ForeColor = UIColors.TextSub,
                TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(16), y, Math.Max(S(80), S(306) - control.Width), S(38)) });
            control.Location = new Point(S(330) - control.Width, y + (S(38) - control.Height)/2);
            _fields.Controls.Add(control);
            y += S(40);
        }
        void Swatch(string label, string value, Action<string> update)
        {
            var button = new SlimButton(value) { Width = S(116), Height = S(29) };
            void SetColor(string hex)
            {
                button.Text = hex;
                button.BackColor = ThemeManager.ParseColor(hex);
                button.ForeColor = (.2126 * button.BackColor.R + .7152 * button.BackColor.G + .0722 * button.BackColor.B) < 145 ? Color.White : UIColors.TextMain;
            }
            SetColor(value);
            button.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { FullOpen = true, Color = button.BackColor };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                SetColor($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
                update(button.Text);
                Changed();
            };
            Add(label, button);
        }
        void Number(string label, double value, Action<double> update, int min = 0, int max = 80, bool fractional = false)
        {
            var box = new NumericUpDown { Width = S(100), Minimum = min, Maximum = max, DecimalPlaces = fractional ? 1 : 0,
                Increment = fractional ? .5m : 1, Value = (decimal)Math.Clamp(value, min, max) };
            box.ValueChanged += (_, _) => { update((double)box.Value); Changed(); };
            box.AccessibleName = label;
            Add(label, new EditorField(box, 100));
        }
        void Toggle(string label, bool value, Action<bool> update)
        {
            var check = new SlimCheck(value) { AutoSize = false, Size = S(new Size(36, 24)) };
            check.CheckedChanged += (_, _) => { update(check.Checked); Changed(); };
            Add(label, check);
        }

        if (_tab == 0)
        {
            var c = _theme.Color;
            Swatch(LanguageManager.T("Editor.Background"), c.Background, v => c.Background = v);
            Swatch(LanguageManager.T("Editor.GroupSurface"), c.GroupBackground, v => c.GroupBackground = v);
            Swatch(LanguageManager.T("Editor.Title"), c.TextTitle, v => c.TextTitle = v);
            Swatch(LanguageManager.T("Editor.GroupLabel"), c.TextGroup, v => c.TextGroup = v);
            Swatch(LanguageManager.T("Editor.MetricLabel"), c.TextPrimary, v => c.TextPrimary = v);
            Swatch(LanguageManager.T("Editor.Normal"), c.ValueSafe, v => c.ValueSafe = v);
            Swatch(LanguageManager.T("Editor.Warning"), c.ValueWarn, v => c.ValueWarn = v);
            Swatch(LanguageManager.T("Editor.Critical"), c.ValueCrit, v => c.ValueCrit = v);
            Swatch(LanguageManager.T("Editor.Track"), c.BarBackground, v => c.BarBackground = v);
            Swatch(LanguageManager.T("Editor.NormalBar"), c.BarLow, v => c.BarLow = v);
            Swatch(LanguageManager.T("Editor.WarningBar"), c.BarMid, v => c.BarMid = v);
            Swatch(LanguageManager.T("Editor.CriticalBar"), c.BarHigh, v => c.BarHigh = v);
        }
        else if (_tab == 1)
        {
            var f = _theme.Font;
            var names = Task.Run(() => FontFamily.Families.Select(font => { using (font) return font.Name; }).ToArray());
            void Family(string label, string name, Action<string> update)
            {
                var box = new SlimComboBox { Width = S(166) };
                if (string.IsNullOrWhiteSpace(name)) name = f.Family;
                box.Items.Add(name);
                box.SelectedIndex = 0;
                _ = PopulateFonts(box, names);
                box.Inner.SelectionChangeCommitted += (_, _) => { update(box.SelectedIndex == 0 ? name : box.Inner.Text); Changed(); };
                Add(label, box);
            }
            Family(LanguageManager.T("Editor.LabelFont"), f.Family, v => f.Family = v);
            Family(LanguageManager.T("Editor.ValueFont"), f.ValueFamily, v => f.ValueFamily = v);
            Toggle(LanguageManager.T("Editor.Bold"), f.Bold, v => f.Bold = v);
            Number(LanguageManager.T("Editor.TitleSize"), f.Title, v => f.Title = v, 9, 40, true);
            Number(LanguageManager.T("Editor.GroupSize"), f.Group, v => f.Group = v, 9, 40, true);
            Number(LanguageManager.T("Editor.LabelSize"), f.Item, v => f.Item = v, 9, 40, true);
            Number(LanguageManager.T("Editor.ValueSize"), f.Value, v => f.Value = v, 9, 60, true);
        }
        else
        {
            var l = _theme.Layout;
            Toggle(LanguageManager.T("Editor.ShowTitle"), l.ShowTitle, v => l.ShowTitle = v);
            Toggle(LanguageManager.T("Editor.GroupLabels"), l.ShowGroups, v => l.ShowGroups = v);
            Number(LanguageManager.T("Editor.CornerRadius"), l.CornerRadius, v => l.CornerRadius = (int)v);
            Number(LanguageManager.T("Editor.RowHeight"), l.RowHeight, v => l.RowHeight = (int)v, 26, 160);
            Number(LanguageManager.T("Editor.Padding"), l.Padding, v => l.Padding = (int)v, 0, 48);
            Number(LanguageManager.T("Editor.GroupRadius"), l.GroupRadius, v => l.GroupRadius = (int)v);
            Number(LanguageManager.T("Editor.GroupPadding"), l.GroupPadding, v => l.GroupPadding = (int)v);
            Number(LanguageManager.T("Editor.GroupSpacing"), l.GroupSpacing, v => l.GroupSpacing = (int)v);
            Number(LanguageManager.T("Editor.BottomSpacing"), l.GroupBottom, v => l.GroupBottom = (int)v);
            Number(LanguageManager.T("Editor.RowSpacing"), l.ItemGap, v => l.ItemGap = (int)v);
            Number(LanguageManager.T("Editor.LabelOffset"), l.GroupTitleOffset, v => l.GroupTitleOffset = (int)v);
        }
        _fields.ResumeLayout(true);
    }

    private static async Task PopulateFonts(SlimComboBox box, Task<string[]> names)
    {
        try
        {
            var list = await names;
            if (box.IsDisposed) return;
            box.Inner.BeginUpdate();
            try
            {
                string font = box.Text;
                if (font.Length != 0 && !list.Contains(font, StringComparer.OrdinalIgnoreCase))
                {
                    box.Items[0] = $"{font} ({LanguageManager.T("Details.NotInstalled")})";
                    box.SelectedIndex = 0;
                }
                box.Items.AddRange(list.Where(n => !box.Items.Contains(n)).ToArray());
            }
            finally { box.Inner.EndUpdate(); }
        }
        catch (Exception ex) { DiagnosticsLog.Write("Fonts", ex); }
    }

    private void SaveTheme()
    {
        if (ThemeManager.IsPreset(_name))
        {
            if (_dirty) NameTheme(true, false);
            return;
        }
        _theme.Name = _name;
        ThemeFileService.SaveTheme(_name, _theme);
        Text = LanguageManager.T("Menu.ThemeEditor") + "   " + LanguageManager.T("Editor.Saved");
        _dirty = false;
    }

    private void NameTheme(bool copy, bool rename)
    {
        if (rename && (ThemeManager.IsPreset(_name) || _name == Settings.Load().Skin))
        {
            MessageBox.Show(this, LanguageManager.T("Editor.RenameProtected"), Text);
            return;
        }
        if (!copy && !ConfirmDiscard()) return;
        string? name = SlimNamePrompt.Ask(this, LanguageManager.T("Editor.ThemeName"), rename ? _name : "");
        if (name == null) return;
        if (name == _name) return;
        if (!ThemeFileService.IsValidName(name) ||
            ThemeFileService.ListThemes().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, LanguageManager.T("Editor.InvalidName"), Text);
            return;
        }
        if (rename)
        {
            ThemeFileService.RenameTheme(_name, name);
            if (_cfg.Skin == _name) _apply(name);
        }
        else if (copy) ThemeFileService.SaveTheme(name, _theme);
        else ThemeFileService.CreateTheme(name);
        LoadTheme(name);
    }

    private void DeleteTheme()
    {
        if (_name == _cfg.Skin || _name == Settings.Load().Skin || ThemeManager.IsPreset(_name))
        {
            MessageBox.Show(this, LanguageManager.T("Editor.DeleteProtected"), Text);
            return;
        }
        if (MessageBox.Show(this, string.Format(LanguageManager.T("Editor.DeleteTheme"), _name), Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        ThemeFileService.DeleteTheme(_name);
        LoadTheme(_cfg.Skin);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _theme.DisposeFonts();
        base.Dispose(disposing);
    }
}
