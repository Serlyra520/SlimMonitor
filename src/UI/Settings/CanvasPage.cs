using SlimMonitor.Core;
using SlimMonitor.UI.Controls;
using SlimMonitor.ThemeEditor;
using static SlimMonitor.Core.UIUtils;

namespace SlimMonitor.UI.SettingsPage;

internal sealed class CanvasPage : SettingsPageBase
{
    private CanvasLayout Model => Config.Canvas;
    private CanvasMetric Selected => Model.Items[_selected];
    private int _selected;
    private bool _sync;
    private readonly Stack<CanvasLayout> _undo = new(), _redo = new();
    private readonly Dictionary<int, Rectangle> _selection = new();
    private readonly ToolTip _tips = new();
    private bool _ready;
    private Theme? _theme;
    private string? _themeFile;
    private DateTime _themeModified;
    private Dictionary<string, MetricItem> _samples = new();
    private readonly ComboBox _source = DropList(), _layers = DropList(), _style = DropList();
    private readonly NumericUpDown _width = Number(100, 1600), _height = Number(40, 1200);
    private readonly NumericUpDown _x = Number(0, 1600), _y = Number(0, 1200);
    private readonly NumericUpDown _w = Number(56, 1600), _h = Number(24, 1200), _size = Number(9, 60);
    private readonly TextBox _unit = new() { BorderStyle = BorderStyle.FixedSingle };
    private readonly VisibilityButton _showName = new(), _showUnit = new();
    private readonly TextBox _name = new() { BorderStyle = BorderStyle.FixedSingle };
    private readonly SlimCheck _snap = new(true), _use = new(false);
    private readonly SlimButton _remove = new(LanguageManager.T("Editor.Remove"));
    private readonly SlimButton _ink = new(""), _paper = new("");
    private readonly Surface _surface = new();
    private readonly SlimComboBox _presets = new() { Width = S(154), Margin = S(new Padding(0, 5, 6, 0)) };
    private readonly SlimButton _deletePreset = new(LanguageManager.T("Editor.Delete"));
    private readonly List<Control> _manualColors = new();
    internal FlowLayoutPanel PresetBar { get; } = new()
    {
        Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
        Padding = S(new Padding(0, 13, 20, 0)), BackColor = UIColors.MainBg
    };
    private Point _origin;
    private Rectangle _start;
    private bool _resize;

    private static ComboBox DropList() => new NoScrollComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    private static NumericUpDown Number(int min, int max) => new() { Minimum = min, Maximum = max, BorderStyle = BorderStyle.FixedSingle };
    private sealed class Surface : Panel
    {
        public Surface() { DoubleBuffered = true; ResizeRedraw = true; TabStop = true; SetStyle(ControlStyles.Selectable, true); }
        protected override bool IsInputKey(Keys key) => (key & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);
    }

    public override void OnShow()
    {
        if (!_ready)
        {
            SuspendLayout();
            try { CreateEditor(); }
            finally { ResumeLayout(true); }
            _ready = true;
        }
        foreach (var control in _manualColors) control.Enabled = !Config.SmartStyle;
        string file = Config.SmartStyle ? "" : Path.Combine(ThemeManager.ThemeDir, Config.Skin + ".json");
        try
        {
            var modified = Config.SmartStyle ? DateTime.MinValue : File.GetLastWriteTimeUtc(file);
            if (Config.SmartStyle || _themeFile != file || _themeModified != modified)
            {
                var theme = ThemeFileService.LoadTheme(Config.Skin, Config.SmartStyle);
                if (Config.SmartStyle && UI?.AutomaticColors is { } colors) theme.Color = colors;
                _theme?.DisposeFonts();
                _theme = theme;
                _themeFile = file;
                _themeModified = modified;
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _theme?.DisposeFonts();
            _theme = new Theme();
            _themeFile = null;
        }
        _samples = ThemePreviewControl.Samples(Config);
        _sync = true;
        _selection.Clear();
        if (_undo.Concat(_redo).Any(snapshot => snapshot.Items.Any(item => !_samples.ContainsKey(item.Key) ||
            !Config.MonitorItems.Any(m => m.Key == item.Key))))
        {
            _undo.Clear();
            _redo.Clear();
        }
        var names = Config.CanvasPresets.Keys.Prepend(LanguageManager.T("Editor.DefaultLayout")).ToArray();
        if (!_presets.Items.Cast<string>().SequenceEqual(names))
        {
            _presets.Items.Clear();
            _presets.Items.AddRange(names);
            _undo.Clear();
            _redo.Clear();
        }
        _presets.SelectedIndex = Math.Max(0, _presets.Items.IndexOf(Config.ActivePreset));
        _deletePreset.Enabled = _presets.SelectedIndex > 0;
        _use.Checked = Config.CanvasActive;
        _snap.Checked = Model.Snap;
        _sync = false;
        ReloadSources();
        SelectLayer(_selected);
    }

    private void InitPresets()
    {
        _presets.Inner.AccessibleName = LanguageManager.T("Editor.Preset");
        var saveAs = new SlimButton(LanguageManager.T("Editor.SaveAs"));
        PresetBar.Controls.AddRange([_presets, saveAs, _deletePreset]);
        string original = LanguageManager.T("Editor.DefaultLayout");
        _presets.Items.Add(original);
        foreach (string name in Config.CanvasPresets.Keys) _presets.Items.Add(name);
        _presets.SelectedIndex = Math.Max(0, _presets.Items.IndexOf(Config.ActivePreset));
        _deletePreset.Enabled = _presets.SelectedIndex > 0;
        _presets.Inner.SelectedIndexChanged += (_, _) =>
        {
            if (_sync || _presets.SelectedIndex < 0) return;
            _undo.Clear(); _redo.Clear(); _selection.Clear();
            Config.ActivePreset = _presets.SelectedIndex == 0 ? "" : _presets.Text;
            _deletePreset.Enabled = _presets.SelectedIndex > 0;
            _snap.Checked = Model.Snap;
            SelectLayer(0);
        };
        saveAs.Click += (_, _) =>
        {
            string? name = SlimNamePrompt.Ask(this, LanguageManager.T("Editor.PresetName"));
            if (name == null) return;
            if (name.Length == 0 || _presets.Items.Cast<string>().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, LanguageManager.T("Editor.InvalidPreset"), saveAs.Text);
                return;
            }
            Config.CanvasPresets.Add(name, Model.Copy());
            _presets.SelectedIndex = _presets.Items.Add(name);
        };
        _deletePreset.Click += (_, _) =>
        {
            string name = Config.ActivePreset;
            if (name.Length == 0 || MessageBox.Show(this, string.Format(LanguageManager.T("Editor.DeletePreset"), name),
                _deletePreset.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _presets.SelectedIndex = 0;
            Config.CanvasPresets.Remove(name);
            _presets.Items.Remove(name);
        };
    }

    private void CreateEditor()
    {
        InitPresets();
        BackColor = UIColors.MainBg;
        Padding = S(new Padding(22, 0, 22, 8));
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = S(new Padding(0,0,0,10)) };
        _source.Width = S(166);
        _source.AccessibleName = LanguageManager.T("Editor.AddMetric");
        var add = new SlimButton(LanguageManager.T("Editor.AddMetric"), true);
        add.Click += (_, _) => AddMetric();
        var snap = _snap.WithCaption(LanguageManager.T("Editor.Snap"));
        _snap.Checked = Model.Snap;
        _snap.CheckedChanged += (_, _) => { Model.Snap = _snap.Checked; _surface.Invalidate(); };
        var use = _use.WithCaption(LanguageManager.T("Editor.UseCanvas"));
        _use.CheckedChanged += (_, _) =>
        {
            if (_sync) return;
            Config.UseCanvas = _use.Checked;
        };
        var sourceField = new EditorField(_source, 148) { Margin = S(new Padding(0, 5, 8, 0)) };
        snap.Margin = use.Margin = S(new Padding(14, 8, 0, 0));
        var library = new SlimButton(LanguageManager.T("Extra.Library"));
        library.Click += (_, _) => ((SettingsForm)FindForm()!).OpenLibrary(library, selected =>
        {
            var additions = selected.Select(m => m.AddTo(Config.MonitorItems)).ToList();
            ReloadSources();
            _samples = ThemePreviewControl.Samples(Config);
            foreach (var entry in additions)
            {
                _source.SelectedIndex = Config.MonitorItems.IndexOf(entry);
                AddMetric();
            }
        });
        bar.Controls.AddRange([sourceField, add, library, snap, use]);
        var right = new Panel { Dock = DockStyle.Right, Width = S(246), BackColor = Color.White, AutoScroll = true };
        DpiChangedAfterParent += (_, _) => right.Width = (int)Math.Round(246 * DeviceDpi / 96d);
        int y = 12;
        void Row(string label, Control first, Control? second = null)
        {
            var caption = new Label { Text = label, Font = UIFonts.Emphasis(label), ForeColor = UIColors.TextSub, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(12), S(y), S(67), S(28)) };
            right.Controls.Add(caption);
            if (label.Length > 0) first.AccessibleName = label;
            void Field(Control input, int x, int width)
            {
                var control = input is Button ? input : new EditorField(input, width);
                control.SetBounds(S(x), S(y), S(width), S(29));
                right.Controls.Add(control);
            }
            if (second is VisibilityButton eye)
            {
                Field(first, 82, 108);
                Field(eye, 194, 30);
                eye.AccessibleName = label;
                y += 38;
                return;
            }
            Field(first, 82, second == null ? 142 : 68);
            if (second != null) Field(second, 156, 68);
            y += 38;
        }
        void ColorRow(string title, SlimButton button, bool paper)
        {
            var reset = new SlimButton(LanguageManager.T("Editor.FollowTheme"));
            Row(title, button, reset);
            _manualColors.AddRange([button, reset]);
            void Set(string color)
            {
                Checkpoint();
                if (paper) Model.Background = color;
                else Selected.Color = color;
                SyncFields();
            }
            reset.Click += (_, _) => Set("");
            button.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = button.BackColor, FullOpen = true };
                if (dialog.ShowDialog(this) == DialogResult.OK) Set($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            };
        }

        Row(LanguageManager.T("Editor.Canvas"), _width, _height);
        ColorRow(LanguageManager.T("Editor.Background"), _paper, true);
        y += 12;
        Row(LanguageManager.T("Editor.Layer"), _layers);
        Row(LanguageManager.T("Editor.Label"), _name, _showName);
        _showName.Click += (_, _) => { Checkpoint(); Selected.HideLabel = _showName.Shown; SyncFields(); };
        _showUnit.Click += (_, _) => { Checkpoint(); Selected.HideUnit = _showUnit.Shown; SyncFields(); };
        Row(LanguageManager.T("Editor.Unit"), _unit, _showUnit);
        _unit.PlaceholderText = LanguageManager.T("Editor.DefaultUnit");
        _unit.TextChanged += (_, _) =>
        {
            if (_sync) return;
            Checkpoint();
            Selected.Unit = string.IsNullOrWhiteSpace(_unit.Text) ? "" : _unit.Text;
            UpdateVisibility();
            _surface.Invalidate();
        };
        _name.PlaceholderText = LanguageManager.T("Editor.DefaultLabel");
        _style.Items.AddRange([LanguageManager.T("Editor.Meter"), LanguageManager.T("Editor.LabelAndValue"), LanguageManager.T("Editor.Value"), LanguageManager.T("Editor.Stacked")]);
        Row(LanguageManager.T("Editor.Style"), _style);
        Row(LanguageManager.T("Editor.Position"), _x, _y);
        Row(LanguageManager.T("Editor.Dimensions"), _w, _h);
        Row(LanguageManager.T("Editor.ValueSize"), _size);
        ColorRow(LanguageManager.T("Editor.Color"), _ink, false);
        var raise = new SlimButton(LanguageManager.T("Editor.Front"));
        Row("", raise, _remove);
        _x.AccessibleName = "X";
        _y.AccessibleName = "Y";
        _width.AccessibleName = LanguageManager.T("Editor.CanvasWidth");
        _height.AccessibleName = LanguageManager.T("Editor.CanvasHeight");
        _w.AccessibleName = LanguageManager.T("Editor.MetricWidth");
        _h.AccessibleName = LanguageManager.T("Editor.MetricHeight");
        raise.Click += (_, _) =>
        {
            var item = Selected;
            Checkpoint();
        Model.Items.RemoveAt(_selected);
            Model.Items.Add(item);
            SelectLayer(Model.Items.Count - 1);
        };
        _remove.Click += (_, _) => RemoveMetric();
        _layers.SelectedIndexChanged += (_, _) =>
        {
            if (!_sync && _layers.SelectedIndex >= 0) { _selection.Clear(); _selected = _layers.SelectedIndex; SyncFields(); }
        };
        _name.TextChanged += (_, _) => { if (!_sync) { Checkpoint(); Selected.Label = _name.Text.Trim(); UpdateVisibility(); _surface.Invalidate(); } };
        _style.SelectedIndexChanged += (_, _) => { if (!_sync) { Checkpoint(); Selected.Style = (CanvasStyle)_style.SelectedIndex; _surface.Invalidate(); } };
        _size.ValueChanged += (_, _) => { if (!_sync) { Checkpoint(); Selected.Size = (int)_size.Value; _surface.Invalidate(); } };
        foreach (var input in new[] { _width, _height, _x, _y, _w, _h })
            input.ValueChanged += (_, _) =>
            {
                if (_sync) return;
                Checkpoint();
                Model.Width = (int)_width.Value;
                Model.Height = (int)_height.Value;
                Selected.Bounds = new Rectangle((int)_x.Value, (int)_y.Value, (int)_w.Value, (int)_h.Value);
                Model.Fit();
                SyncFields();
            };

        var help = new Label { Dock = DockStyle.Bottom, Height = S(30), ForeColor = UIColors.TextSub,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
            Text = LanguageManager.T("Editor.MoveHelp") };
        _surface.Dock = DockStyle.Fill;
        _surface.BackColor = UIColors.NavHover;
        _surface.AccessibleName = LanguageManager.T("Editor.CanvasPreview");
        _surface.Paint += PaintCanvas;
        _surface.MouseDown += BeginDrag;
        _surface.MouseMove += DragMetric;
        _surface.MouseUp += (_, _) => _surface.Capture = false;
        _surface.KeyDown += MoveMetric;
        Controls.Add(_surface);
        Controls.Add(right);
        Controls.Add(help);
        Controls.Add(bar);
    }


    private void ReloadSources()
    {

        int index = _source.SelectedIndex;
        _source.BeginUpdate();
        _source.Items.Clear();
        foreach (var item in Config.MonitorItems)
        {
            string group = LanguageManager.GetOriginal(item.CachedGroupsKey);
            string label = item.DefaultLabel;
            _source.Items.Add(item.IsExtension || label.Contains(group, StringComparison.OrdinalIgnoreCase) ? label : $"{group}   {label}");
        }
        _source.EndUpdate();
        _source.DropDownWidth = S(386);
        _layers.DropDownWidth = S(360);
        _source.SelectedIndex = _source.Items.Count == 0 ? -1 : index >= 0 && index < _source.Items.Count ? index :
            Math.Max(0, Config.MonitorItems.FindIndex(m => m.Key == "CPU.Load"));
    }

    private void AddMetric()
    {
        if ((uint)_source.SelectedIndex >= (uint)Config.MonitorItems.Count) return;
        Checkpoint();
        var item = new CanvasMetric { Key = Config.MonitorItems[_source.SelectedIndex].Key };
        var source = Config.MonitorItems[_source.SelectedIndex].Source;
        if (source != null) item.Style = CanvasStyle.Pair;
        int width = Math.Min(Model.Width - 16, source == null ? 160 : 320);
        bool placed = false;
        for (int y = 8; y <= Model.Height - 32 && !placed; y += 8)
            for (int x = 8; x <= Model.Width - width; x += 8)
            {
                item.Place(new Rectangle(x, y, width, 32), Model);
                if (Model.Items.TrueForAll(other => !other.Bounds.IntersectsWith(item.Bounds)))
                {
                    placed = true;
                    break;
                }
            }
        if (!placed)
        {
            Model.Height = Math.Min(1200, Model.Height + 40);
            item.Place(new Rectangle(8, Model.Height - 40, width, 32), Model);
        }
        Model.Items.Add(item);
        SelectLayer(Model.Items.Count - 1);
    }

    private void RemoveMetric()
    {
        if (Model.Items.Count == 1) return;
        Checkpoint();
        Model.Items.RemoveAt(_selected);
        SelectLayer(Math.Min(_selected, Model.Items.Count - 1));
    }

    private void SelectLayer(int index)
    {
        if (Model.Items.Count == 0) return;
        _selection.Clear();
        _selected = index = Math.Clamp(index, 0, Model.Items.Count - 1);
        _sync = true;
        _layers.BeginUpdate();
        for (int i = 0; i < Model.Items.Count; i++)
        {
            string label = $"{i + 1}   {_samples[Model.Items[i].Key].Label}";
            if (i == _layers.Items.Count) _layers.Items.Add(label);
            else if (!label.Equals(_layers.Items[i])) _layers.Items[i] = label;
        }
        while (_layers.Items.Count > Model.Items.Count) _layers.Items.RemoveAt(_layers.Items.Count - 1);
        _layers.SelectedIndex = index;
        _layers.EndUpdate();
        _sync = false;
        SyncFields();
    }

    private void SyncFields()
    {
        _sync = true;
        _width.Value = Model.Width;
        _height.Value = Model.Height;
        _x.Value = Selected.Bounds.X;
        _y.Value = Selected.Bounds.Y;
        _w.Value = Selected.Bounds.Width;
        _h.Value = Selected.Bounds.Height;
        _size.Value = Selected.Size;
        UpdateVisibility();
        _name.Text = Selected.Label;
        _unit.Text = Selected.Unit;
        _style.SelectedIndex = (int)Selected.Style;
        _remove.Enabled = Model.Items.Count > 1;
        _ink.BackColor = ThemeManager.ParseColor(Config.SmartStyle || string.IsNullOrEmpty(Selected.Color) ? _theme!.Color.ValueSafe : Selected.Color);
        _paper.BackColor = ThemeManager.ParseColor(Config.SmartStyle || string.IsNullOrEmpty(Model.Background) ? _theme!.Color.Background : Model.Background);
        _tips.SetToolTip(_ink, $"#{_ink.BackColor.R:X2}{_ink.BackColor.G:X2}{_ink.BackColor.B:X2}");
        _tips.SetToolTip(_paper, $"#{_paper.BackColor.R:X2}{_paper.BackColor.G:X2}{_paper.BackColor.B:X2}");
        _sync = false;
        _surface.Invalidate();
    }

    private void UpdateVisibility()
    {
        var defaults = _samples.GetValueOrDefault(Selected.Key)?.BoundConfig;
        _showName.Shown = !(Selected.HideLabel ?? (Selected.Label.Length == 0 && defaults?.HidePanelLabel == true));
        _showUnit.Shown = !(Selected.HideUnit ?? (Selected.Unit.Length == 0 && defaults?.HidePanelUnit == true));
        _tips.SetToolTip(_showName, LanguageManager.T(_showName.Shown ? "Editor.HideMetricLabel" : "Editor.ShowMetricLabel"));
        _tips.SetToolTip(_showUnit, LanguageManager.T(_showUnit.Shown ? "Editor.HideMetricUnit" : "Editor.ShowMetricUnit"));
    }

    private float Zoom => Math.Max(.05f, Math.Min(ScaleFactor,
        Math.Min((_surface.Width - S(40f)) / Model.Width, (_surface.Height - S(40f)) / Model.Height)));
    private Point Offset => new((_surface.Width - (int)(Model.Width * Zoom))/2, (_surface.Height - (int)(Model.Height * Zoom))/2);

    private Rectangle BoundsOf(CanvasMetric metric)
    {
        var r = CanvasRenderer.Pixels(metric.Bounds, Zoom);
        r.Offset(Offset);
        return r;
    }
    private Rectangle HandleOf(CanvasMetric item)
    {
        var r = BoundsOf(item);
        return new Rectangle(r.Right - S(6), r.Bottom - S(6), S(10), S(10));
    }

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        if (_theme == null || _surface.Width < 5) return;
        var g = e.Graphics;
        if (Model.Snap)
        {
            int dot = Math.Max(1, S(1));
            using var grid = new SolidBrush(Color.FromArgb(193, 210, 216));
            int spacing = Math.Max(8, S(16));
            for (int x = Offset.X % spacing; x < _surface.Width; x += spacing)
                for (int y = Offset.Y % spacing; y < _surface.Height; y += spacing)
                    g.FillRectangle(grid, x, y, dot, dot);
        }
        var state = g.Save();
        g.TranslateTransform(Offset.X, Offset.Y);
        g.SetClip(new Rectangle(0, 0, (int)(Model.Width*Zoom), (int)(Model.Height*Zoom)));
        g.FillRectangle(UIUtils.GetBrush(Config.SmartStyle || string.IsNullOrEmpty(Model.Background) ? _theme.Color.Background : Model.Background), g.ClipBounds);
        CanvasRenderer.Draw(g, Model, _theme, Zoom, _samples, preview: true, automatic: Config.SmartStyle);
        g.Restore(state);
        using var pen = new Pen(UIColors.Primary, Math.Max(1, ScaleFactor));
        foreach (var index in _selection.Keys)
            if (index < Model.Items.Count) g.DrawRectangle(pen, BoundsOf(Model.Items[index]));
        g.DrawRectangle(pen, BoundsOf(Selected));
        using var brush = new SolidBrush(UIColors.Primary);
        g.FillRectangle(brush, HandleOf(Selected));
    }

    private void BeginDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _surface.Focus();
        _resize = HandleOf(Selected).Contains(e.Location);
        if (!_resize)
        {
            int index = Model.Items.FindLastIndex(item => BoundsOf(item).Contains(e.Location));
            if (index == -1) { _surface.Capture = false; return; }
            if (ModifierKeys.HasFlag(Keys.Control))
            {
                if (!_selection.Remove(index) && index != _selected) _selection.Add(index, Model.Items[index].Bounds);
                _surface.Capture = false;
                _surface.Invalidate();
                return;
            }
            if (index != _selected && !_selection.ContainsKey(index)) SelectLayer(index);
        }
        Checkpoint();
        foreach (var key in _selection.Keys.ToArray()) _selection[key] = Model.Items[key].Bounds;
        _origin = e.Location;
        _start = Selected.Bounds;
        _surface.Capture = true;
    }

    private void DragMetric(object? sender, MouseEventArgs e)
    {
        if (!_surface.Capture || e.Button != MouseButtons.Left)
        {
            _surface.Cursor = HandleOf(Selected).Contains(e.Location) ? Cursors.SizeNWSE :
                Model.Items.Exists(m => BoundsOf(m).Contains(e.Location)) ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        int step = Model.Snap ? 4 : 1;
        int dx = (int)Math.Round((e.X - _origin.X) / Zoom / step) * step;
        int dy = (int)Math.Round((e.Y - _origin.Y) / Zoom / step) * step;
        Place(_start, dx, dy, _resize);
    }

    private void Checkpoint()
    {
        if (_undo.Count >= 60)
        {
            var recent = _undo.Take(40).Reverse().ToArray();
            _undo.Clear();
            foreach (var layout in recent) _undo.Push(layout);
        }
        _undo.Push(Model.Copy());
        _redo.Clear();
    }

    private void MoveMetric(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode is Keys.Z or Keys.Y)
        {
            var source = e.KeyCode == Keys.Z ? _undo : _redo;
            var destination = e.KeyCode == Keys.Z ? _redo : _undo;
            if (source.TryPop(out var layout))
            {
                destination.Push(Model.Copy());
                if (Config.ActivePreset == "") Config.DefaultCanvas = layout;
                else Config.CanvasPresets[Config.ActivePreset] = layout;
                SelectLayer(_selected);
            }
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Delete) RemoveMetric();
        else
        {
            var (x, y) = e.KeyCode switch
            {
                Keys.Up => (0, -1), Keys.Down => (0, 1), Keys.Left => (-1, 0), Keys.Right => (1, 0), _ => (0, 0)
            };
            if (x == 0 && y == 0) return;
            Checkpoint();
            foreach (var key in _selection.Keys.ToArray()) _selection[key] = Model.Items[key].Bounds;
            Place(Selected.Bounds, x, y, e.Shift);
        }
        e.Handled = true;
    }

    private void Place(Rectangle r, int dx, int dy, bool resize)
    {
        if (resize)
        {
            r.Width = Math.Min(Model.Width - r.X, r.Width + dx);
            r.Height = Math.Min(Model.Height - r.Y, r.Height + dy);
        }
        else
        {
            if (_selection.Count > 0)
            {
                Rectangle union = r;
                foreach (var other in _selection.Values) union = Rectangle.Union(union, other);
                if (Model.Snap && _surface.Capture)
                {
                    for (int i = 0; i < Model.Items.Count; i++)
                    {
                        if (i == _selected || _selection.ContainsKey(i)) continue;
                        var other = Model.Items[i].Bounds;
                        if (Math.Abs(union.Left + dx - other.Left) <= 2) dx = other.Left - union.Left;
                        if (Math.Abs(union.Top + dy - other.Top) <= 2) dy = other.Top - union.Top;
                    }
                }
                dx = Math.Clamp(dx, -union.Left, Math.Max(-union.Left, Model.Width - union.Right));
                dy = Math.Clamp(dy, -union.Top, Math.Max(-union.Top, Model.Height - union.Bottom));
                foreach (var (index, start) in _selection)
                {
                    var target = start;
                    target.Offset(dx, dy);
                    Model.Items[index].Place(target, Model);
                }
            }
            else if (Model.Snap && _surface.Capture)
            {
                foreach (var item in Model.Items)
                {
                    if (item == Selected) continue;
                    if (Math.Abs(r.Left + dx - item.Bounds.Left) <= 2) dx = item.Bounds.Left - r.Left;
                    if (Math.Abs(r.Top + dy - item.Bounds.Top) <= 2) dy = item.Bounds.Top - r.Top;
                }
            }
            r.Offset(dx, dy);
        }
        Selected.Place(r, Model);
        SyncFields();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tips.Dispose(); _theme?.DisposeFonts(); }
        base.Dispose(disposing);
    }
}
