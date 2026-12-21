using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SlimMonitor.Core;
using SlimMonitor.Core.Actions;
using SlimMonitor.UI.Controls;
using SlimMonitor.UI.SettingsPage;

namespace SlimMonitor.UI
{
    public class SettingsForm : Form
    {
        private bool _originalLogEnabled;
        private Settings _cfg; // Live Settings
        private Settings _draftCfg; // Draft Settings
        private UIController _ui;
        private MainForm _mainForm;
        
        private readonly Panel _settingsView = new() { Dock = DockStyle.Fill };
        private MetricPicker? _picker;
        private readonly Label _heading = new();
        private Control? _presetBar;
        private SlimButton _library = null!;
        private FlowLayoutPanel _pnlNavContainer = null!;
        private BufferedPanel _pnlContent = null!;
        
        // 缓存所有页面实例
        private readonly Dictionary<string, Lazy<SettingsPageBase>> _pages = new();
        private string _currentKey = "";

        public SettingsForm(Settings cfg, UIController ui, MainForm mainForm, string? initialPage = null)
        { 
            _cfg = cfg; 
            _ui = ui; 
            _mainForm = mainForm;
            
            // ★★★ Draft 机制核心：创建深拷贝 ★★★
            _draftCfg = _cfg.DeepClone();
            _originalLogEnabled = _cfg.LogEnabled;
            
            InitializeComponent(); 
            
            InitPages();
            SwitchPage(initialPage != null && _pages.ContainsKey(initialPage) ? initialPage : "MainPanel");
        }

        private void InitializeComponent()
        {
            UIUtils.ScaleFactor = this.DeviceDpi / 96f;

            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            UIFonts.ScreenFactor = Helpers.AdaptiveAppearance.TextFactor(screen, UIUtils.ScaleFactor);
            _library = new SlimButton(LanguageManager.T("Extra.Library"));
            DoubleBuffered = true;
            Text = LanguageManager.T("Menu.SettingsPanel");
            Icon = Properties.Resources.AppIcon;
            StartPosition = FormStartPosition.CenterScreen;
            Font = UIFonts.Regular(9);
            ForeColor = UIColors.TextMain;
            BackColor = UIColors.MainBg;
            MinimumSize = UIUtils.S(new Size(864, 550));
            Size = UIUtils.S(new Size(942, 700));
            Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));

            var side = new Panel { Dock = DockStyle.Left, Width = UIUtils.S(180), BackColor = UIColors.SidebarBg };
            var logo = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(84) };
            logo.Controls.Add(new BrandMark { Location = new Point(UIUtils.S(18),UIUtils.S(24)), Size = UIUtils.S(new Size(34,34)) });
            logo.Controls.Add(new Label { Text = "SlimMonitor", Font = UIFonts.For("SlimMonitor", 11, FontStyle.Bold),
                AutoSize = true, Location = new Point(UIUtils.S(58), UIUtils.S(28)) });
            _pnlNavContainer = new FlowLayoutPanel {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
            };
            side.Controls.Add(_pnlNavContainer);
            side.Controls.Add(logo);

            var body = new Panel { Dock = DockStyle.Fill };
            _heading.Dock = DockStyle.Top;
            _heading.Font = UIFonts.Bold(15);
            _heading.TextAlign = ContentAlignment.MiddleLeft;
            _heading.Height = UIUtils.S(66);
            _heading.Padding = UIUtils.S(new Padding(22, 0, 0, 0));
            _heading.Controls.Add(_library);
            _library.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            _library.Location = new Point(_heading.Width - _library.Width - UIUtils.S(22), UIUtils.S(15));
            _library.Click += (_, _) =>
            {
                var page = (MonitorPage)_pages["Monitor"].Value;
                page.Save();
                OpenLibrary(_library, page.AddMetrics);
            };
            var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = UIUtils.S(62) };
            var flowBtns = new FlowLayoutPanel {
                Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
                Padding = UIUtils.S(new Padding(0, 10, 18, 0)), WrapContents = false
            };
            var btnOk = new SlimButton(LanguageManager.T("Menu.OK"), true);
            var btnCancel = new SlimButton(LanguageManager.T("Menu.Cancel"), false);
            var btnApply = new SlimButton(LanguageManager.T("Menu.Apply"), false);
            var btnReset = new SlimButton(LanguageManager.T("Menu.Reset"), false) { ForeColor = UIColors.TextSub, BackColor = UIColors.MainBg };

            btnOk.Click += async (s, e) => { if (!await ApplySettings(closeAfter: true) || IsDisposed) return; this.DialogResult = DialogResult.OK; this.Close(); };
            btnCancel.Click += (s, e) => { this.DialogResult = DialogResult.Cancel; this.Close(); };
            btnApply.Click += async (s, e) => await ApplySettings();
            
            btnReset.Click += (s, e) => 
            {
                if (MessageBox.Show(LanguageManager.T("Menu.ResetConfirm"), LanguageManager.T("Menu.Reset"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    try 
                    {
                        Settings.GlobalBlockSave = true;
                        SettingsHelper.DeleteStoredSettings();
                        Program.RestartRequested = true;
                        Close();
                        _mainForm.BeginInvoke(_mainForm.Close);
                    }
                    catch (Exception ex) { Settings.GlobalBlockSave = false; MessageBox.Show(ex.Message); }
                }
            };

            AcceptButton = btnOk;
            CancelButton = btnCancel;
            btnReset.Location = new Point(UIUtils.S(22), UIUtils.S(12));
            btnReset.AutoSize = false;
            flowBtns.Controls.AddRange([btnOk, btnCancel, btnApply]);
            pnlBottom.Controls.Add(btnReset);
            pnlBottom.Controls.Add(flowBtns);
            _pnlContent = new BufferedPanel { Dock = DockStyle.Fill };
            body.Controls.Add(_pnlContent);
            body.Controls.Add(pnlBottom);
            body.Controls.Add(_heading);
            _settingsView.Controls.Add(body);
            _settingsView.Controls.Add(side);
            Controls.Add(_settingsView);
        }

        // 指标库与设置共用顶层窗口，避免置顶浮窗、任务栏和多屏环境中出现不可见的模态窗口。
        internal void OpenLibrary(Control origin, Action<ExtraMetric[]> add)
        {
            if (_picker != null) return;
            var picker = new MetricPicker();
            var accept = AcceptButton;
            var cancel = CancelButton;
            picker.Finished += selected =>
            {
                _picker = null;
                picker.Dispose();
                _settingsView.Visible = true;
                AcceptButton = accept;
                CancelButton = cancel;
                if (selected.Length != 0) add(selected);
                origin.Focus();
            };
            _picker = picker;
            AcceptButton = CancelButton = null;
            _settingsView.Visible = false;
            Controls.Add(picker);
            picker.BringToFront();
            picker.FocusSearch();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_picker != null && keyData == Keys.Escape)
            {
                _picker.Cancel();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_picker != null && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _picker.Cancel();
            }
            base.OnFormClosing(e);
        }

        private void InitPages()
        {
            _pnlNavContainer.Controls.Clear();
            _pages.Clear();
            
            // 注册所有页面
            AddNav("MainPanel", LanguageManager.T("Menu.MainFormSettings"), static () => new MainPanelPage());
            AddNav("Canvas", LanguageManager.T("Menu.Canvas"), static () => new CanvasPage());
            AddNav("Taskbar", LanguageManager.T("Menu.TaskbarSettings"), static () => new TaskbarPage());
            AddNav("Monitor", LanguageManager.T("Menu.MonitorItemDisplay"), static () => new MonitorPage());
            AddNav("Threshold", LanguageManager.T("Menu.Thresholds"), static () => new ThresholdPage());
            AddNav("System", LanguageManager.T("Menu.SystemHardwar"), static () => new SystemHardwarePage());

            _pnlNavContainer.PerformLayout();
        }

        private void AddNav(string key, string text, Func<SettingsPageBase> create)
        {
            _pages[key] = new Lazy<SettingsPageBase>(() =>
            {
                var page = create();
                page.SetContext(_draftCfg, _mainForm, _ui);
                return page;
            });
            string glyph = key switch
            {
                "MainPanel" => "\uE7F4", "Canvas" => "\uE91B", "Taskbar" => "\uE737",
                "Monitor" => "\uE8FD", "Threshold" => "\uEA8F", _ => "\uE713"
            };
            var btn = new SlimNavBtn(text, glyph) { Tag = key };
            btn.Click += (s, e) => SwitchPage(key);
            _pnlNavContainer.Controls.Add(btn);
        }

        public void SwitchPage(string key)
        {
            if (_currentKey == key || !_pages.TryGetValue(key, out var factory)) return;
            var previous = _currentKey.Length == 0 ? null : _pages[_currentKey].Value;
            previous?.Save();
            var page = factory.Value;
            _pnlContent.SuspendLayout();
            try
            {
                if (page.Parent == null)
                {
                    page.Visible = false;
                    page.Size = _pnlContent.ClientSize;
                    _pnlContent.Controls.Add(page);
                }
                page.OnShow();
                page.BringToFront();
                page.Visible = true;
                if (previous != null) previous.Visible = false;
                _library.Visible = key == "Monitor";
                if (page is CanvasPage canvas && _presetBar == null)
                {
                    _presetBar = canvas.PresetBar;
                    _heading.Controls.Add(_presetBar);
                }
                if (_presetBar != null) _presetBar.Visible = page is CanvasPage;
                foreach (var button in _pnlNavContainer.Controls.OfType<SlimNavBtn>())
                {
                    bool active = Equals(button.Tag, key);
                    if (active) _heading.Text = button.Text;
                    if (active == button.IsActive) continue;
                    button.IsActive = active;
                    button.Invalidate();
                }
                _currentKey = key;
            }
            finally { _pnlContent.ResumeLayout(true); }
        }

        internal void MergeDraft()
        {
            // 日志窗口可独立启停。只有用户在本窗口更改了开关，才提交草稿中的值。
            if (_draftCfg.LogEnabled == _originalLogEnabled) _draftCfg.LogEnabled = _cfg.LogEnabled;
            SettingsChanger.Merge(_cfg, _draftCfg);
            _originalLogEnabled = _cfg.LogEnabled;
            if (_pages["System"].IsValueCreated) _pages["System"].Value.OnShow();
        }

        private async Task<bool> ApplySettings(bool closeAfter = false)
        {
            bool oldAutoStart = _cfg.AutoStart;
            bool languageChanged = _cfg.Language != _draftCfg.Language;

            if (_currentKey == "Monitor")
            {
                _pages["Monitor"].Value.Save();
            }
            
            // ★★★ Draft 机制核心：提交事务 ★★★
            // 1. 全局校验 (防止全隐藏死锁)
            bool noInteractiveWindow = AppActions.NeedsTray(_draftCfg);
            if (noInteractiveWindow)
            {
                // 自动纠正：如果所有可交互入口都被封死（隐藏或穿透+隐藏托盘），强制显示托盘
                _draftCfg.HideTrayIcon = false;
                MessageBox.Show(LanguageManager.T("Editor.TrayRequired"), "SlimMonitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            if (_cfg.OverlayHotkey != _draftCfg.OverlayHotkey && !_mainForm.TryHotkey(_draftCfg.OverlayHotkey))
            {
                MessageBox.Show(this, LanguageManager.T("Editor.ShortcutBusy"), "SlimMonitor",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (oldAutoStart != _draftCfg.AutoStart)
            {
                Enabled = false;
                try { await Task.Run(() => SlimMonitor.SystemServices.AutoStart.Set(_draftCfg.AutoStart)); }
                catch (Exception ex)
                {
                    _mainForm.TryHotkey(_cfg.OverlayHotkey);
                    DiagnosticsLog.Write("AutoStart", ex);
                    if (!IsDisposed) MessageBox.Show(this, LanguageManager.T("Editor.TaskFailed") + "\n" + ex.Message, Text);
                    return false;
                }
                finally { if (!IsDisposed) Enabled = true; }
                if (IsDisposed) return false;
            }

            // 2. 合并变更到 Live Settings
            MergeDraft();

            // 3. 持久化保存
            _cfg.Save();
            
            // 4. 应用副作用 (刷新界面)
            AppActions.ApplyAllSettings(_cfg, _mainForm, _ui);
            if (languageChanged && !closeAfter)
            {
                string page = _currentKey;
                Close();
                _mainForm.BeginInvoke(() => _mainForm.OpenSettings(page));
            }
            return true;

        }
    }
}
