using SlimMonitor.Core;
using SlimMonitor.UI.Controls;
using static SlimMonitor.Core.UIUtils;

namespace SlimMonitor.UI.SettingsPage;

public sealed class MonitorPage : SettingsPageBase
{
    private const int Metric = 0, Alias = 1, Unit = 2, ShowItem = 3, Up = 4, Down = 5, LabelButton = 6, UnitButton = 7;
    private readonly MetricGrid _grid = new();
    private readonly SlimButton _panelTab = new(LanguageManager.T("Menu.Automatic"));
    private readonly SlimButton _barTab = new(LanguageManager.T("Menu.Taskbar"));
    private readonly SlimCheck _onlyVisible = new(false);
    private readonly Control _filter;
    private readonly SlimButton _titles = new(LanguageManager.T("Editor.HideTitles"));
    private readonly Label _hint;
    private readonly List<Row> _rows = new();
    private bool _taskbar;
    private int _itemCount = -1;
    private Point _hover = new(-1, -1);
    private static readonly Color Field = Color.FromArgb(243, 247, 249);
    private static readonly Color Group = Color.FromArgb(229, 243, 241);
    private static readonly Color Muted = Color.FromArgb(183, 196, 205);

    private sealed record Row(string Group, MonitorItemConfig? Item, List<MonitorItemConfig> Members);

    private sealed class MetricGrid : DataGridView
    {
        public MetricGrid()
        {
            DoubleBuffered = true;
            Dock = DockStyle.Fill;
            VirtualMode = true;
            RowHeadersVisible = AllowUserToAddRows = AllowUserToDeleteRows = false;
            AllowUserToResizeRows = AllowUserToResizeColumns = false;
            MultiSelect = false;
            ShowCellToolTips = true;
            BackgroundColor = UIColors.CardBg;
            BorderStyle = BorderStyle.None;
            CellBorderStyle = DataGridViewCellBorderStyle.None;
            EnableHeadersVisualStyles = false;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight = S(38);
            RowTemplate.Height = S(43);
            EditMode = DataGridViewEditMode.EditOnEnter;
            AccessibleName = LanguageManager.T("Menu.MonitorItemDisplay");
            DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UIColors.CardBg, ForeColor = UIColors.TextMain,
                SelectionBackColor = UIColors.CardBg, SelectionForeColor = UIColors.TextMain,
                Font = UIFonts.Regular(9), Padding = S(new Padding(14, 9, 14, 9))
            };
            ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UIColors.MainBg, ForeColor = UIColors.TextSub,
                Font = UIFonts.Bold(9), Padding = S(new Padding(10, 0, 0, 0))
            };
            void Add(string label, int weight, bool readOnly, bool button = false)
            {
                DataGridViewColumn column = button ? new DataGridViewButtonColumn() : new DataGridViewTextBoxColumn();
                column.HeaderText = LanguageManager.T(label);
                column.ReadOnly = readOnly;
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                column.FillWeight = weight;
                if (button)
                {
                    column.MinimumWidth = TextRenderer.MeasureText(column.HeaderText, ColumnHeadersDefaultCellStyle.Font).Width + S(16);
                    column.HeaderCell.Style.Padding = Padding.Empty;
                    column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                }
                Columns.Add(column);
            }
            Add("Menu.MonitorItem", 30, true);
            Add("Menu.name", 24, false);
            Add("Menu.Unit", 14, false);
            Add("Menu.showHide", 14, true, true);
            Add("Editor.Up", 9, true, true);
            Add("Editor.Down", 9, true, true);
            Add("Editor.Label", 1, true, true);
            Add("Menu.Unit", 1, true, true);
            foreach (int index in new[] { LabelButton, UnitButton })
            {
                var cell = Columns[index];
                cell.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                cell.MinimumWidth = cell.Width = S(34);
            }
            Columns[LabelButton].DisplayIndex = 2;
            Columns[UnitButton].DisplayIndex = 4;
            Columns[Up].MinimumWidth = Columns[Down].MinimumWidth = Math.Max(Columns[Up].MinimumWidth, Columns[Down].MinimumWidth);
        }
    }

    public MonitorPage()
    {
        BackColor = UIColors.MainBg;
        Padding = S(new Padding(22, 0, 22, 0));
        var tabs = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = S(new Padding(0, 0, 0, 6))
        };
        _filter = _onlyVisible.WithCaption(LanguageManager.T("Menu.OnlyShowEnabled"));
        _filter.Margin = S(new Padding(12, 8, 0, 0));
        _panelTab.Click += (_, _) => SwitchTab(false);
        _barTab.Click += (_, _) => SwitchTab(true);
        _onlyVisible.CheckedChanged += (_, _) => UpdateRows();
        _titles.Margin = S(new Padding(12, 3, 0, 0));
        _titles.Click += (_, _) =>
        {
            Save();
            if (AllTitlesHidden()) Config.HiddenGroupTitles.Clear();
            else Config.HiddenGroupTitles.UnionWith(Config.MonitorItems.Select(i => i.UIGroup));
            RefreshTitles();
            _grid.Invalidate();
        };
        tabs.Controls.AddRange([_panelTab, _barTab, _filter, _titles]);
        _hint = new Label
        {
            ForeColor = UIColors.TextSub,
            Dock = DockStyle.Bottom, Height = S(42), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
        };
        _grid.CellValueNeeded += ReadCell;
        _grid.CellValuePushed += WriteCell;
        _grid.CellBeginEdit += (_, e) => e.Cancel = e.ColumnIndex == Unit && _rows[e.RowIndex].Item == null;
        _grid.CellClick += (_, e) =>
        {
            if ((uint)e.RowIndex >= (uint)_rows.Count) return;
            if (e.ColumnIndex is LabelButton or UnitButton) ToggleField(e.RowIndex, e.ColumnIndex);
            if (e.ColumnIndex == ShowItem) Toggle(e.RowIndex);
            if (e.ColumnIndex is Up or Down) MoveRow(e.RowIndex, e.ColumnIndex == Up ? -1 : 1);
        };
        var remove = new ContextMenuStrip();
        remove.Items.Add(LanguageManager.T("Editor.RemoveMetric"), null, (_, _) => RemoveSelected());
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || _rows[e.RowIndex].Item?.IsExtension != true) return;
            _grid.CurrentCell = _grid[Metric, e.RowIndex];
            remove.Show(Cursor.Position);
        };
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && !_grid.IsCurrentCellInEditMode) { RemoveSelected(); e.Handled = true; }
        };
        Disposed += (_, _) => remove.Dispose();
        _grid.CellPainting += PaintCell;
        _grid.CellToolTipTextNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= (uint)_rows.Count) return;
            if (e.ColumnIndex is LabelButton or UnitButton)
            {
                e.ToolTipText = FieldAction(_rows[e.RowIndex], e.ColumnIndex);
                return;
            }
            if (e.ColumnIndex is < Metric or > Unit) return;
            string text = _grid[e.ColumnIndex, e.RowIndex].Value?.ToString() ?? "";
            if (TextRenderer.MeasureText(text, UIFonts.For(text)).Width > _grid.Columns[e.ColumnIndex].Width - S(28))
                e.ToolTipText = text;
        };
        _grid.CellMouseEnter += (_, e) => Hover(e.ColumnIndex, e.RowIndex);
        _grid.MouseLeave += (_, _) => Hover(-1, -1);
        _grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is TextBox box)
            {
                box.BorderStyle = BorderStyle.None;
                box.BackColor = UIColors.CardBg;
            }
        };
        Controls.AddRange([_grid, _hint, tabs]);
    }

    private string? _language;

    public override void OnShow()
    {
        if (_itemCount != Config.MonitorItems.Count || _language != LanguageManager.CurrentLang) SwitchTab(_taskbar, true);
        _language = LanguageManager.CurrentLang;
    }

    public override void Save() => _grid.EndEdit();

    internal void AddMetrics(ExtraMetric[] selected)
    {
        foreach (var source in selected)
        {
            var item = source.AddTo(Config.MonitorItems);
            if (_taskbar) item.VisibleInTaskbar = true;
            else item.VisibleInPanel = true;
        }
        UpdateRows();
    }

    private void RemoveSelected()
    {
        if (_grid.CurrentCell is not { RowIndex: >= 0 } cell || _rows[cell.RowIndex].Item is not { IsExtension: true } item) return;
        if (MessageBox.Show(this, string.Format(LanguageManager.T("Editor.ConfirmRemove"), item.DefaultLabel),
            LanguageManager.T("Editor.RemoveMetric"), MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Save();
        Config.MonitorItems.Remove(item);
        foreach (var layout in Config.CanvasPresets.Values.Append(Config.DefaultCanvas))
        {
            layout.Items.RemoveAll(layer => layer.Key == item.Key);
            if (layout.Items.Count == 0) layout.Items.Add(new CanvasMetric { Key = "CPU.Load", Bounds = new Rectangle(0, 0, 100, 32) });
        }
        UpdateRows();
    }

    private void SwitchTab(bool taskbar, bool force = false)
    {
        if (!force && taskbar == _taskbar) return;
        Save();
        _taskbar = taskbar;
        _filter.Visible = taskbar;
        _titles.Visible = !taskbar;
        RefreshTitles();
        _hint.Text = LanguageManager.T(taskbar ? "Editor.TaskbarHint" : "Menu.MonitorItemTip");
        _barTab.BackColor = _panelTab.ForeColor = taskbar ? UIColors.Primary : Color.White;
        _panelTab.BackColor = _barTab.ForeColor = taskbar ? Color.White : UIColors.Primary;
        _grid.Columns[Alias].HeaderText = LanguageManager.T(taskbar ? "Menu.short" : "Menu.name");
        UpdateRows();
    }

    private List<MonitorItemConfig> TaskbarOrder() => Config.MonitorItems
        .OrderBy(m => m.TaskbarSortIndex).ToList();

    private List<List<MonitorItemConfig>> PanelGroups() => Config.MonitorItems
        .OrderBy(m => m.SortIndex).GroupBy(m => m.UIGroup).Select(group => group.ToList()).ToList();

    private void UpdateRows(int focus = -1, int column = Metric)
    {
        Save();
        _grid.SuspendLayout();
        try
        {
            _hover = new(-1, -1);
            _grid.CurrentCell = null;
            _itemCount = Config.MonitorItems.Count;
            _rows.Clear();
            if (_taskbar)
            {
                var all = TaskbarOrder();
                foreach (var item in all)
                    if (!_onlyVisible.Checked || item.VisibleInTaskbar)
                        _rows.Add(new Row(item.UIGroup, item, all));
            }
            else
            {
                foreach (var group in PanelGroups())
                {
                    _rows.Add(new Row(group[0].UIGroup, null, group));
                    foreach (var item in group) _rows.Add(new Row(item.UIGroup, item, group));
                }
            }
            _grid.RowCount = _rows.Count;
            if (focus >= 0 && _rows.Count > 0) _grid.CurrentCell = _grid[column, Math.Min(focus, _rows.Count - 1)];
            else if (_rows.Count > 0) _grid.FirstDisplayedScrollingRowIndex = 0;
            _grid.Invalidate();
        }
        finally { _grid.ResumeLayout(true); }
    }

    private bool AllTitlesHidden() => Config.MonitorItems.All(item => Config.HiddenGroupTitles.Contains(item.UIGroup));

    private void RefreshTitles()
    {
        _titles.Text = LanguageManager.T(AllTitlesHidden() ? "Editor.ShowTitles" : "Editor.HideTitles");
        _titles.Width = TextRenderer.MeasureText(_titles.Text, _titles.Font).Width + S(24);
    }

    private bool IsHidden(Row row, int column)
    {
        if (row.Item is not { } item) return Config.HiddenGroupTitles.Contains(row.Group);
        if (column is Alias or LabelButton) return _taskbar ? item.HideTaskbarLabel : item.HidePanelLabel;
        return _taskbar ? item.HideTaskbarUnit : item.HidePanelUnit;
    }

    private string FieldAction(Row row, int column)
    {
        if (column == UnitButton && row.Item == null) return "";
        string what = row.Item == null ? "GroupTitle" : column == LabelButton ? "MetricLabel" : "MetricUnit";
        return LanguageManager.T("Editor." + (IsHidden(row, column) ? "Show" : "Hide") + what);
    }

    private void ToggleField(int index, int column)
    {
        Save();
        var row = _rows[index];
        if (row.Item is not { } item)
        {
            if (column != LabelButton) return;
            if (!Config.HiddenGroupTitles.Remove(row.Group)) Config.HiddenGroupTitles.Add(row.Group);
            RefreshTitles();
        }
        else if (column == LabelButton)
        {
            if (_taskbar) item.HideTaskbarLabel = !item.HideTaskbarLabel;
            else item.HidePanelLabel = !item.HidePanelLabel;
        }
        else if (_taskbar) item.HideTaskbarUnit = !item.HideTaskbarUnit;
        else item.HidePanelUnit = !item.HidePanelUnit;
        _grid.InvalidateRow(index);
    }

    private bool? Visibility(Row row)
    {
        if (row.Item != null) return _taskbar ? row.Item.VisibleInTaskbar : row.Item.VisibleInPanel;
        int visible = row.Members.Count(m => m.VisibleInPanel);
        return visible == 0 ? false : visible == row.Members.Count ? true : null;
    }

    private string UnitOf(MonitorItemConfig item) => MetricUtils.GetUnitStr(item.Key, 0,
        _taskbar ? MetricUtils.UnitContext.SettingsTaskbar : MetricUtils.UnitContext.SettingsPanel, settings: Config);

    private void ReadCell(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        var row = _rows[e.RowIndex];
        var item = row.Item;
        e.Value = e.ColumnIndex switch
        {
            Metric => item == null ? LanguageManager.GetOriginal("Groups." + row.Group)
                : item.DefaultLabel,
            Alias => item == null ? Config.GroupAliases.GetValueOrDefault(row.Group, "")
                : _taskbar ? string.IsNullOrEmpty(item.TaskbarLabel) ? item.DefaultShort : item.TaskbarLabel : item.UserLabel,
            Unit when item != null => (_taskbar ? item.UnitTaskbar : item.UnitPanel) switch
                { null => UnitOf(item), var unit => unit },
            LabelButton or UnitButton => FieldAction(row, e.ColumnIndex),
            ShowItem => LanguageManager.T(Visibility(row) switch { true => "Menu.Enable", false => "Menu.Off", null => "Editor.Partial" }),
            Up or Down => LanguageManager.T(e.ColumnIndex == Up ? "Editor.MoveUp" : "Editor.MoveDown"),
            _ => ""
        };
    }

    private void WriteCell(object? sender, DataGridViewCellValueEventArgs e)
    {
        var row = _rows[e.RowIndex];
        string value = e.Value?.ToString() ?? "";
        if (row.Item is not { } item)
        {
            var alias = value.Trim();
            if (alias.Length == 0 || alias == LanguageManager.GetOriginal("Groups." + row.Group)) Config.GroupAliases.Remove(row.Group);
            else Config.GroupAliases[row.Group] = alias;
        }
        else if (e.ColumnIndex == Unit)
        {
            string? unit = string.IsNullOrWhiteSpace(value) || value == UnitOf(item) ? null : value;
            if (_taskbar) item.UnitTaskbar = unit;
            else item.UnitPanel = unit;
        }
        else if (e.ColumnIndex == Alias)
        {
            var alias = value.Trim();
            if (_taskbar) item.TaskbarLabel = alias == item.DefaultShort ? "" : alias;
            else item.UserLabel = alias.Equals(item.DefaultLabel, StringComparison.OrdinalIgnoreCase) ? "" : alias;
        }
    }

    private void Toggle(int index)
    {
        var row = _rows[index];
        bool next = Visibility(row) != true;
        if (row.Item == null)
            foreach (var member in row.Members) member.VisibleInPanel = next;
        else if (_taskbar) row.Item.VisibleInTaskbar = next;
        else row.Item.VisibleInPanel = next;
        if (_taskbar && _onlyVisible.Checked) UpdateRows(index, ShowItem);
        else
        {
            _grid.InvalidateColumn(ShowItem);
            if (!_taskbar) _grid.InvalidateColumn(Metric);
        }
    }

    private void MoveRow(int index, int step)
    {
        if (!CanMove(index, step < 0 ? Up : Down)) return;
        var row = _rows[index];
        int next = index + step;
        if (_taskbar)
        {
            var all = row.Members;
            int from = all.IndexOf(row.Item!), to = all.IndexOf(_rows[next].Item!);
            all.RemoveAt(from);
            all.Insert(to, row.Item!);
            for (int i = 0; i < all.Count; i++) all[i].TaskbarSortIndex = i;
        }
        else
        {
            var groups = PanelGroups();
            int pos = groups.FindIndex(group => group[0].UIGroup == row.Group);
            if (row.Item == null)
            {
                next = index + step * (groups[pos + step].Count + 1);
                (groups[pos], groups[pos + step]) = (groups[pos + step], groups[pos]);
            }
            else
            {
                var group = groups[pos];
                int i = group.IndexOf(row.Item);
                (group[i], group[i + step]) = (group[i + step], group[i]);
            }
            int order = 0;
            foreach (var member in groups.SelectMany(group => group)) member.SortIndex = order++;
        }
        UpdateRows(next, step < 0 ? Up : Down);
    }

    private bool CanMove(int index, int column)
    {
        int step = column == Up ? -1 : 1;
        int next = index + step;
        if (next < 0 || next >= _rows.Count) return false;
        if (_taskbar) return true;
        var row = _rows[index];
        if (row.Item == null) return step < 0 || index + row.Members.Count + 1 < _rows.Count;
        return _rows[next].Item != null && row.Group == _rows[next].Group;
    }

    private void Hover(int column, int index)
    {
        if (_hover.Y >= 0 && _hover.Y < _grid.RowCount) _grid.InvalidateRow(_hover.Y);
        _hover = new Point(column, index);
        if (index < 0 || index >= _rows.Count) { _grid.Cursor = Cursors.Default; return; }
        _grid.Cursor = column switch
        {
            Alias => Cursors.IBeam,
            Unit when _rows[index].Item != null => Cursors.IBeam,
            LabelButton or ShowItem => Cursors.Hand,
            UnitButton when _rows[index].Item != null => Cursors.Hand,
            Up or Down when CanMove(index, column) => Cursors.Hand,
            _ => Cursors.Default
        };
        _grid.InvalidateRow(index);
    }

    private void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex < 0 || e.RowIndex >= _rows.Count || e.Graphics is not { } g) return;
        e.Handled = true;
        var rect = e.CellBounds;
        int col = e.ColumnIndex;
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsClipping;
        if (e.RowIndex < 0)
        {
            using var header = new SolidBrush(UIColors.MainBg);
            g.FillRectangle(header, rect);
            if (col is LabelButton or UnitButton) return;
            rect.Inflate(-S(4), 0);
            if (col < ShowItem) rect.X += S(10);
            TextRenderer.DrawText(g, _grid.Columns[col].HeaderText, UIFonts.Bold(9), rect, UIColors.TextSub,
                flags | (col >= ShowItem ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
            return;
        }

        var row = _rows[e.RowIndex];
        bool group = row.Item == null;
        bool hovered = _hover.Y == e.RowIndex;
        bool hot = hovered && _hover.X == col;
        bool focused = _grid.ContainsFocus && _grid.CurrentCellAddress == new Point(col, e.RowIndex);
        bool editing = focused && _grid.IsCurrentCellInEditMode;
        int x = rect.Left + rect.Width / 2, y = rect.Top + rect.Height / 2;
        var bg = group ? Group : hovered ? UIColors.NavHover : UIColors.CardBg;
        using var fill = new SolidBrush(bg);
        g.FillRectangle(fill, rect);
        var state = g.Save();
        if (col == Metric)
        {
            var text = rect;
            text.Inflate(-S(14), 0);
            if (group)
            {
                UIColors.Round(g, new Rectangle(rect.Left + S(6), y-S(8), S(3), S(16)), S(1), UIColors.Primary);
                string count = $"{row.Members.Count(m => m.VisibleInPanel)} / {row.Members.Count}";
                int width = TextRenderer.MeasureText(g, count, UIFonts.For(count), Size.Empty, flags).Width + S(8);
                TextRenderer.DrawText(g, count, UIFonts.For(count), text, UIColors.TextSub, flags | TextFormatFlags.Right);
                text.Width = Math.Max(0, text.Width - width);
            }
            else if (!_taskbar) { text.X += S(9); text.Width -= S(9); }
            string label = e.Value?.ToString() ?? "";
            TextRenderer.DrawText(g, label, group ? UIFonts.Bold(9) : UIFonts.For(label), text,
                group ? UIColors.Primary : UIColors.TextMain, flags);
        }
        else if (col is LabelButton or UnitButton)
        {
            if (col == LabelButton || !group)
                VisibilityButton.Draw(g, rect, !IsHidden(row, col), hot, _grid.DeviceDpi / 96f);
        }
        else if (col == ShowItem)
        {
            var track = new Rectangle(x - S(18), y - S(12), S(36), S(24));
            SlimCheck.DrawTrack(g, track, Visibility(row), true);
        }
        else if (col is Up or Down)
        {
            bool enabled = CanMove(e.RowIndex, col);
            if (enabled && hot) UIColors.Round(g, new Rectangle(x-S(14), y-S(14), S(28), S(28)), S(7), UIColors.NavSelected);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int dy = col == Up ? S(2) : -S(2);
            var ink = !enabled ? Muted : hot ? UIColors.Primary : UIColors.TextSub;
            g.DrawLines(UIUtils.GetPen(ink, S(1.6f)), new Point[] { new(x-S(5), y+dy), new(x,y-dy), new(x+S(5),y+dy) });
        }
        else if (col == Alias || !group)
        {
            var field = Rectangle.Inflate(rect, -S(6), -S(7));
            UIColors.Round(g, field, S(6), group || hovered || focused ? UIColors.CardBg : Field,
                focused ? UIColors.Primary : hot ? UIColors.Border : null);
            if (!editing)
            {
                string value = e.Value?.ToString() ?? "";
                field.Inflate(-S(8), 0);
                TextRenderer.DrawText(g, value, UIFonts.For(value), field, IsHidden(row, col) ? Color.SlateGray : UIColors.TextSub, flags);
            }
        }

        // 原生 Focus 绘制会在局部重绘时留下交错的黑边，焦点只在当前单元格内绘制。
        if (focused && col is not (Alias or Unit))
            UIColors.Round(g, Rectangle.Inflate(rect, -S(4), -S(4)), S(6), Color.Transparent, UIColors.Primary);
        g.Restore(state);
    }
}
