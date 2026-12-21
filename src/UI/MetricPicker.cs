using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using SlimMonitor.src.Core;
using SlimMonitor.src.SystemServices;
using SlimMonitor.src.UI.Controls;
using static SlimMonitor.src.Core.UIUtils;

namespace SlimMonitor.src.UI;

internal sealed class MetricPicker : UserControl
{
    private readonly TextBox _search = new() { PlaceholderText = T("Search") };
    private readonly TextBox _address = new() { PlaceholderText = T("Address") };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true,
        BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        HideSelection = false, ShowItemToolTips = true, ForeColor = UIColors.TextMain
    };
    private readonly Label _hint = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = UIColors.TextSub };
    private readonly LiteButton _confirm = new(T("Add"), true);
    private readonly Dictionary<string, ExtraMetric> _selected = new();
    private readonly List<LiteButton> _tabs = new();
    private readonly List<ExtraMetric> _options = new();
    private readonly Panel _target = new() { Dock = DockStyle.Top, Height = S(44) };
    private string _section = "";
    private int _version;
    private bool _loading;
    private bool _addressEdited;
    internal event Action<ExtraMetric[]>? Finished;
    internal void Cancel() => Finished?.Invoke([]);
    internal void FocusSearch() => _search.Focus();
    private static string T(string key) => LanguageManager.T("Extra." + key);

    public MetricPicker()
    {
        Dock = DockStyle.Fill;
        AccessibleName = T("Library");
        DoubleBuffered = true;
        Font = UIFonts.Regular(9);
        BackColor = UIColors.MainBg;
        Padding = S(new Padding(18, 16, 18, 12));
        var heading = new Label
        {
            Dock = DockStyle.Top, Text = T("Library"), Height = S(48), ForeColor = UIColors.TextMain,
            Font = UIFonts.Bold(15), TextAlign = ContentAlignment.MiddleLeft
        };
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(47), WrapContents = false };
        foreach (var section in new[] { "System", "Sensors", "Disks", "Process", "Network" })
        {
            var tab = new LiteButton(T(section)) { Tag = section };
            tab.Click += (_, _) => LoadSection(section);
            _tabs.Add(tab);
            tabs.Controls.Add(tab);
        }
        var filter = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(46), WrapContents = false };
        var refresh = new LiteButton(T("Refresh"));
        refresh.Click += (_, _) => LoadSection(_section);
        _search.AccessibleName = T("Search");
        var debounce = new System.Windows.Forms.Timer { Interval = 160 };
        _search.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        debounce.Tick += (_, _) => { debounce.Stop(); Filter(); };
        Disposed += (_, _) => debounce.Dispose();
        filter.Controls.AddRange([new EditorField(_search, 420), refresh]);
        var targetLabel = new Label { Text = T("Address"), AutoSize = true, Location = new Point(S(4), S(7)), ForeColor = UIColors.TextSub };
        _address.AccessibleName = T("Address");
        _address.TextChanged += (_, _) =>
        {
            if (_section != "Network" || _loading) return;
            _addressEdited = true;
            foreach (var key in _selected.Where(x => x.Value.Kind is "Latency" or "Loss").Select(x => x.Key).ToArray())
                _selected.Remove(key);
            AddNetwork();
            Filter();
        };
        _target.Controls.AddRange([targetLabel, new EditorField(_address, 330) { Left = S(140) }]);
        _list.Columns.Add(T("Metric"), S(275));
        _list.Columns.Add(T("Device"), S(270));
        _list.Columns.Add(T("Unit"), S(118));
        _list.Resize += (_, _) =>
        {
            if (_list.Columns.Count > 1) _list.Columns[1].Width = Math.Max(S(135), _list.Width - S(419));
        };
        _list.ItemChecked += (_, e) =>
        {
            if (_loading || e.Item.Tag is not ExtraMetric m) return;
            if (e.Item.Checked) _selected[m.Key] = m;
            else _selected.Remove(m.Key);
            UpdateCount();
        };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = S(62) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = S(new Padding(0, 12, 0, 0)) };
        var cancel = new LiteButton(LanguageManager.T("Menu.Cancel"));
        cancel.Click += (_, _) => Cancel();
        _confirm.Click += (_, _) => Finished?.Invoke(_selected.Values.ToArray());
        _confirm.Width = S(112);
        _confirm.EnabledChanged += (_, _) => _confirm.BackColor = _confirm.Enabled ? UIColors.Primary : UIColors.Border;
        actions.Controls.AddRange([cancel, _confirm]);
        _hint.Dock = DockStyle.Fill;
        footer.Controls.AddRange([_hint, actions]);
        Controls.AddRange([_list, footer, _target, filter, tabs, heading]);
        LoadSection("System");
    }

    private static string DefaultGateway()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString() ?? "";
        }
        catch (NetworkInformationException) { return ""; }
    }

    private void LoadSection(string section)
    {
        int version = ++_version;
        _section = section;
        foreach (var tab in _tabs)
        {
            bool chosen = Equals(tab.Tag, section);
            tab.BackColor = chosen ? UIColors.NavSelected : UIColors.MainBg;
            tab.ForeColor = chosen ? UIColors.Primary : UIColors.TextSub;
        }
        _target.Visible = section == "Network";
        _options.Clear();
        _search.Clear();
        Filter();
        if (section == "System")
        {
            _options.AddRange(Discover(section));
            _hint.Text = T("SystemHint");
            Filter();
            return;
        }

        if (section == "Network")
        {
            AddNetwork();
            Filter();
            if (_addressEdited || _address.Text.Length != 0) return;
        }
        _hint.Text = T("Loading");
        _ = Task.Run(() => Query(section, version));
    }

    private void Query(string section, int version)
    {
        List<ExtraMetric>? options = null;
        string? gateway = null;
        try
        {
            if (section == "Network") gateway = DefaultGateway();
            else options = Discover(section);
        }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }

        this.PostToUi(() =>
        {
            if (version != _version) return;
            if (section == "Network")
            {
                if (_addressEdited) return;
                _loading = true;
                try { _address.Text = gateway ?? ""; }
                finally { _loading = false; }
                AddNetwork();
            }
            else
            {
                if (options != null) _options.AddRange(options);
                _hint.Text = _options.Count == 0 ? T("Unavailable") : T(section + "Hint");
            }
            Filter();
        });
    }

    private void AddNetwork()
    {
        _options.Clear();
        _options.Add(new ExtraMetric("Connections"));
        string target = _address.Text.Trim();
        if (NetworkProbe.ValidTarget(target))
        {
            foreach (string kind in new[] { "Latency", "Loss" })
                _options.Add(new ExtraMetric(kind, target, target));
            _hint.Text = T("NetworkHint");
        }
        else _hint.Text = T("InvalidIP");
    }

    internal static List<ExtraMetric> Discover(string section)
    {
        var items = new List<ExtraMetric>();
        if (section == "Sensors")
            return HardwareMonitor.Instance?.DiscoverSensors().DistinctBy(m => m.Key).ToList() ?? [];
        if (section == "System")
        {
            foreach (string kind in new[] { "Available", "Commit", "Limit", "CommitLoad", "PageUsed", "PageSize",
                "BatteryHealth", "Cycles", "Runtime", "Low1", "Low01", "FrameTime" })
                items.Add(new ExtraMetric(kind));
        }
        if (section == "Disks")
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady))
                foreach (string kind in new[] { "Used", "Free", "Active", "ReadRate", "WriteRate" })
                    items.Add(new ExtraMetric(kind, drive.Name[..2], drive.Name[..2]));
            foreach (var (id, name) in SystemReadings.Disks()) items.Add(new ExtraMetric("Health", id, name));
        }
        if (section == "Process")
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (p.Id > 0) names.Add(p.ProcessName); }
                    catch (InvalidOperationException) { }
            foreach (var name in names)
                foreach (string kind in new[] { "ProcessCpu", "ProcessRam", "ProcessGpu", "ProcessUp", "ProcessDown" })
                    items.Add(new ExtraMetric(kind, name, name));
        }
        return items;
    }

    private void Filter()
    {
        string filter = _search.Text.Trim();
        _loading = true;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var m in _options)
            {
                string title = m.Title;
                string device = m.Kind switch
                {
                    "Available" or "Commit" or "Limit" or "CommitLoad" or "PageSize" or "PageUsed" => T("Memory"),
                    "Cycles" or "BatteryHealth" or "Runtime" => T("Battery"),
                    "Low1" or "Low01" or "FrameTime" => "Windows ETW",
                    "Connections" => "TCP",
                    _ => m.Device
                };
                if (m.IsSensor)
                {
                    string suffix = m.Root[(m.Root.LastIndexOf('/') + 1)..];
                    if (int.TryParse(suffix, out int index)) device = $"#{index}   {device}";

                }
                if (filter.Length > 0 && !$"{title} {device} {m.Sensor} {m.Target} {m.Kind}".Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                string unit = m.Unit switch { "B" => "KB / MB / GB", "B/s" => "KB/s / MB/s", _ => m.Unit };
                _list.Items.Add(new ListViewItem(new[] { title, device, unit }) {
                    Tag = m, Checked = _selected.ContainsKey(m.Key), ToolTipText = m.IsSensor ? m.Sensor + "  " + m.Target : m.Label
                });
            }
        }
        finally { _list.EndUpdate(); _loading = false; }
        UpdateCount();
    }

    private void UpdateCount()
    {
        _confirm.Enabled = _selected.Count != 0;
        _confirm.Text = _selected.Count == 0 ? T("Add") : $"{T("Add")} ({_selected.Count})";
    }
}
