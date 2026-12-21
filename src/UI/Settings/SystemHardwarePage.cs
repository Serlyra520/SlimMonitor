using System.Globalization;
using SlimMonitor.Core;
using SlimMonitor.SystemServices;
using SlimMonitor.UI.Controls;
using SlimMonitor.UI.Helpers;

namespace SlimMonitor.UI.SettingsPage
{
    public class SystemHardwarePage : GroupedSettingsPage
    {
        private SlimComboBox _cbDisk = null!, _cbNet = null!, _cbGpu = null!, _cbMobo = null!;
        private SlimComboBox _cbFanCpu = null!, _cbFanPump = null!, _cbFanCase = null!;
        private SlimComboBox _cbBattery = null!;
        private bool _scanning;

        protected override void BuildGroups()
        {
            CreateSystemCard();
            CreateTools();
            CreateSamplingCard();
            CreateLogCard();
            AddCollapsedGroup("Editor.Sources", CreateSourceCard, PopulateAsyncData);
            AddCollapsedGroup("Menu.Calibration", CreateCalibrationCard);
        }

        private async void PopulateAsyncData()
        {
            var monitor = HardwareMonitor.Instance;
            if (monitor == null || _scanning) return;
            _scanning = true;
            try
            {
                var data = await Task.Run(() =>
                {
                    lock (monitor.SyncLock)
                    {
                        var pc = monitor.ComputerInstance;
                        return (Disks: HardwareScanner.Devices(pc, h => h.HardwareType == LibreHardwareMonitor.Hardware.HardwareType.Storage),
                            Nets: HardwareScanner.Devices(pc, h => h.HardwareType == LibreHardwareMonitor.Hardware.HardwareType.Network),
                            Batteries: HardwareScanner.Devices(pc, h => h.HardwareType == LibreHardwareMonitor.Hardware.HardwareType.Battery),
                            Gpus: HardwareScanner.Devices(pc, HardwareScanner.IsGpuHardware),
                            Fans: HardwareScanner.BoardOptions(pc, LibreHardwareMonitor.Hardware.SensorType.Fan),
                            Board: HardwareScanner.BoardOptions(pc, LibreHardwareMonitor.Hardware.SensorType.Temperature));
                    }
                });
                this.PostToUi(() =>
                {
                    void Fill(SlimComboBox box, List<HardwareScanner.Option> options, string current)
                    {
                        box.Inner.BeginUpdate();
                        box.Items.Clear();
                        box.AddItem(LanguageManager.T("Menu.Auto"), "");
                        foreach (var option in options) box.AddItem(option.Label, option.Value);
                        var legacy = options.Where(o => o.Name.Equals(current, StringComparison.OrdinalIgnoreCase)).ToArray();
                        box.SelectValue(legacy.Length == 1 ? legacy[0].Value : current);
                        box.Inner.EndUpdate();
                    }

                    Fill(_cbDisk, data.Disks, Config.PreferredDisk);
                    Fill(_cbNet, data.Nets, Config.PreferredNetwork);
                    Fill(_cbMobo, data.Board, Config.PreferredMoboTemp);
                    Fill(_cbFanCpu, data.Fans, Config.PreferredCpuFan);
                    Fill(_cbFanPump, data.Fans, Config.PreferredCpuPump);
                    Fill(_cbFanCase, data.Fans, Config.PreferredCaseFan);
                    Fill(_cbGpu, data.Gpus, Config.PreferredGpu);
                    Fill(_cbBattery, data.Batteries, Config.PreferredBattery);
                });
            }
            catch (Exception ex) { DiagnosticsLog.Write("Hardware.Sources", ex); }
            finally { this.PostToUi(() => _scanning = false); }
        }

        private void CreateTools()
        {
            var group = new SlimSettingsGroup(LanguageManager.T("Editor.Tools"));
            var actions = new FlowLayoutPanel
            {
                Padding = UIUtils.S(new Padding(0, 0, 0, 5))
            };
            void Add(string key, Action click)
            {
                var button = new SlimButton(LanguageManager.T("Menu." + key));
                button.Click += (_, _) => click();
                actions.Controls.Add(button);
            }
            Add("HardwareInfo", () => { using var info = new HardwareInfoForm(); info.ShowDialog(this); });
            Add("Traffic", () => { using var traffic = new TrafficHistoryForm(Settings.Load()); traffic.ShowDialog(this); });
            Add("About", () => { using var about = new AboutForm(); about.ShowDialog(this); });
            // TableLayoutPanel 在测量自动高度时会先按单列宽度排版。
            actions.SizeChanged += (_, _) =>
                actions.Height = actions.GetPreferredSize(new Size(actions.Width, 0)).Height;
            group.AddFullItem(actions);
            actions.Dock = DockStyle.Top;
            AddGroupToPage(group);
        }

        private void CreateLogCard()
        {
            var group = new SlimSettingsGroup(LanguageManager.T("Editor.LogTitle"));
            var enabled = new SlimCheck(Config.LogEnabled) { AccessibleName = LanguageManager.T("Editor.LogTitle") };
            RegisterRefresh(() => enabled.Checked = Config.LogEnabled);
            group.AddHeaderAction(enabled);
            group.ShowFields(enabled.Checked);
            enabled.CheckedChanged += (_, _) =>
            {
                Config.LogEnabled = enabled.Checked;
                group.ShowFields(enabled.Checked);
            };

            void Limit(string title, string suffix, int current, int max, Action<int> update)
            {
                var input = new NumericUpDown { Minimum = 1, Maximum = max, Value = Math.Clamp(current, 1, max) };
                input.ValueChanged += (_, _) => update((int)input.Value);
                string label = $"{LanguageManager.T(title)} ({suffix})";
                input.AccessibleName = label;
                group.AddItem(new SlimSettingsItem(label, new EditorField(input, 96)));
            }
            Limit("Editor.LogInterval", "s", Config.LogIntervalSeconds, 3600, value => Config.LogIntervalSeconds = value);
            Limit("Editor.LogSize", "MB", Config.LogSizeMB, 4096, value => Config.LogSizeMB = value);
            Limit("Editor.LogTime", "min", Config.LogMinutes, 43200, value => Config.LogMinutes = value);
            group.AddHint(LanguageManager.T("Editor.LogTip"));
            AddGroupToPage(group);
        }

        private void CreateSamplingCard()
        {
            var group = new SlimSettingsGroup(LanguageManager.T("Editor.Sampling"));


            group.AddToggle(this, "Menu.UseWinPerCounters", () => Config.UseWinPerCounters, v => Config.UseWinPerCounters = v);

            group.AddToggle(this, "Menu.IgnoreSMBTraffic",
                () => Config.IgnoreSmbTraffic,
                v => Config.IgnoreSmbTraffic = v
            );

            var days = new[] { 0, 30, 90, 365, 1095, Config.TrafficRetentionDays }.Distinct().Order().ToArray();
            group.AddComboIndex(this, "Traffic.Keep", days.Select(n => n == 0 ? LanguageManager.T("Traffic.Forever") :
                string.Format(LanguageManager.T("Traffic.Days"), n)),
                () => Array.IndexOf(days, Config.TrafficRetentionDays), i => Config.TrafficRetentionDays = days[i]);

            string[] memOptions = { LanguageManager.T("Menu.Percent"), LanguageManager.T("Menu.UsedSize") };
            group.AddComboIndex(this, "Menu.MemoryDisplayMode", memOptions,
                () => Config.MemoryDisplayMode,
                idx => Config.MemoryDisplayMode = idx
            );

            int[] rates = { 100, 200, 300, 500, 600, 700, 800, 1000, 1500, 2000, 3000 };
            group.AddCombo(this, "Menu.Refresh", rates.Select(r => r + " ms"),
                () => Config.RefreshMs + " ms",
                v => Config.RefreshMs = MetricUtils.ParseInt(v)
            );

            AddGroupToPage(group);
        }

        private void CreateSourceCard(SlimSettingsGroup group)
        {
            var strAuto = LanguageManager.T("Menu.Auto");
            group.AddToggle(this, "Extra.ScanPowerDevices", () => Config.ScanPowerDevices, value => Config.ScanPowerDevices = value);
            group.AddToggle(this, "Extra.ScanControllers", () => Config.ScanControllers, value => Config.ScanControllers = value);
            _cbDisk = group.AddComboPair(this, LanguageManager.T("Menu.DiskSource"), [(strAuto, "")],
                () => Config.PreferredDisk, v => Config.PreferredDisk = v ?? "");
            _cbNet = group.AddComboPair(this, LanguageManager.T("Menu.NetworkSource"), [(strAuto, "")],
                () => Config.PreferredNetwork, v => Config.PreferredNetwork = v ?? "");
            _cbGpu = group.AddComboPair(this, LanguageManager.T("Menu.GpuSource"), [(strAuto, "")],
                () => Config.PreferredGpu, v => Config.PreferredGpu = v ?? "");
            _cbBattery = group.AddComboPair(this, LanguageManager.T("Menu.BatterySource"), [(strAuto, "")],
                () => Config.PreferredBattery, v => Config.PreferredBattery = v ?? "");
            _cbMobo = group.AddComboPair(this, LanguageManager.T("Items.MOBO.Temp"), [(strAuto, "")],
                () => Config.PreferredMoboTemp, v => Config.PreferredMoboTemp = v ?? "");
            _cbFanCpu = group.AddComboPair(this, LanguageManager.T("Items.CPU.Fan"), [(strAuto, "")],
                () => Config.PreferredCpuFan, v => Config.PreferredCpuFan = v ?? "");
            _cbFanPump = group.AddComboPair(this, LanguageManager.T("Items.CPU.Pump"), [(strAuto, "")],
                () => Config.PreferredCpuPump, v => Config.PreferredCpuPump = v ?? "");
            _cbFanCase = group.AddComboPair(this, LanguageManager.T("Items.CASE.Fan"), [(strAuto, "")],
                () => Config.PreferredCaseFan, v => Config.PreferredCaseFan = v ?? "");
        }

        private void CreateCalibrationCard(SlimSettingsGroup group)
        {
            group.AddHint(LanguageManager.T("Menu.CalibrationTip"));
            foreach (var rule in HardwareCalibration.Rules)
            {
                string Manual() => Config.ManualLimits.TryGetValue(rule.Key, out var limit)
                    ? limit.ToString(CultureInfo.InvariantCulture) : "";
                var input = new SlimNumberInput(Manual(), rule.Unit, width: 110, allowEmpty: true);
                input.Inner.PlaceholderText = rule.Learned(Config).ToString("0", CultureInfo.InvariantCulture);
                input.Inner.TextChanged += (_, _) =>
                {
                    string text = input.Inner.Text.Trim();
                    if (text.Length == 0) Config.ManualLimits.Remove(rule.Key);
                    else if (SlimNumberInput.TryNumber(text, out double value)
                        && value >= 1 && value <= rule.ManualCeiling)
                        Config.ManualLimits[rule.Key] = (float)value;
                    else { input.Inner.ForeColor = UIColors.TextCrit; return; }
                    input.Inner.ForeColor = UIColors.TextMain;
                };
                input.Inner.Leave += (_, _) => input.Inner.Text = Manual();
                group.AddItem(new SlimSettingsItem(LanguageManager.T("Items." + rule.Key), input));
            }
        }

        private void CreateSystemCard()
        {
            var group = new SlimSettingsGroup(LanguageManager.T("Menu.SystemSettings"));

            group.AddComboIndex(this, "Menu.Language", ["简体中文", "English"],
                () => LanguageManager.Normalize(Config.Language) == "zh" ? 0 : 1,
                index => Config.Language = index == 0 ? "zh" : "en");

            group.AddToggle(this, "Menu.AutoStart", () => Config.AutoStart, v => Config.AutoStart = v);

            bool installed = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;
            group.AddLink(LanguageManager.T(installed ? "Menu.PawnInstalled" : "Menu.PawnMissing"), LanguageManager.T("Menu.DriverSetup"), () =>
            {
                string setup = Path.Combine(AppContext.BaseDirectory, "resources", "PawnIO_setup.exe");
                if (File.Exists(setup)) SystemActions.OpenUrl(setup);
                else MessageBox.Show(this, LanguageManager.T("Editor.MissingPawn"), "PawnIO");
            });

            if (!installed || HardwareMonitor.Instance?.CpuTemperatureMissing == true)
                group.AddHint(LanguageManager.T(installed ? "Menu.CpuTempUnavailable" : "Menu.PawnRequired"));

            group.AddToggle(this, "Menu.HideTrayIcon",
                () => Config.HideTrayIcon,
                v => Config.HideTrayIcon = v);

            group.AddToggle(this, "Updates.Auto", () => Config.CheckUpdates, v => Config.CheckUpdates = v);
            AddGroupToPage(group);
        }

    }
}
