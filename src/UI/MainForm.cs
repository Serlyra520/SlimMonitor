using SlimMonitor.Core;
using SlimMonitor.SystemServices;
using SlimMonitor.UI;
using SlimMonitor.UI.Helpers;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SlimMonitor
{
    public class MainForm : Form
    {
        private readonly Settings _cfg = Settings.Load();
        private UIController? _ui;
        
        // ★★★ 双助手架构 ★★★
        private readonly MainFormWinHelper _winHelper;
        private readonly MainFormBizHelper _bizHelper;
        private readonly int _wmTaskbarCreated;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private readonly System.Windows.Forms.Timer _displayTimer = new() { Interval = 600 };
        protected override bool ShowWithoutActivation => true;

        private Point _dragOffset;
        private readonly CancellationTokenSource _lifetime = new();
        private bool _rebuildTaskbar;
        private readonly System.Windows.Forms.Timer _updates = new();
        private readonly OverlayHotkey _hotkey = new();
        internal bool TryHotkey(Keys keys) => _hotkey.TrySet(Handle, keys);


        // 防止 Win11 自动隐藏无边框 + 无任务栏窗口
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW
                cp.ExStyle &= ~0x00040000; // WS_EX_APPWINDOW
                if (_cfg != null && _cfg.TopMost)
                {
                    cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST，防止句柄重建后丢失置顶样式
                }
                
                // [Fix] 启动时应用鼠标穿透配置，防止因句柄重建导致样式丢失
                if (_cfg != null && _cfg.ClickThrough)
                {
                    cp.ExStyle |= 0x20; // WS_EX_TRANSPARENT
                    cp.ExStyle |= 0x80000; // WS_EX_LAYERED (必须配合才能实现完整穿透)
                }

                return cp;
            }
        }

        // ========== 代理方法 (保持兼容性) ==========
        public void SetClickThrough(bool enable) => _winHelper.SetClickThrough(enable);
        internal bool DockedAway => _bizHelper.IsHidden;
        internal void RevealForLayout() { if (_bizHelper.IsHidden) _bizHelper.ForceShow(); }
        public void ConfigureRecovery() => _bizHelper.StartTopMostTimer();
        public void InitAutoHideTimer() => _bizHelper.StartTimer();
        public void StopAutoHideTimer() => _bizHelper.StopTimer();
        public void HideTrayIcon() => _bizHelper.SetTrayVisible(false);
        public void ShowTrayIcon() => _bizHelper.SetTrayVisible(true);
        public void RebuildMenus() => _bizHelper.RebuildMenus();
        public void ShowNotification(string title, string text, ToolTipIcon icon) => _bizHelper.ShowNotification(title, text, icon);
        
        // 供 Helper 调用
        public void ToggleLayoutMode() => _bizHelper.ToggleLayoutMode();
        public void EnsureVisibleAndSavePos() => _bizHelper.SavePos();
        public void ApplyRoundedCorners() => _winHelper.ApplyRoundedCorners();
        public void RefreshTopMost(bool forceReinsert = false) => _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert);
        
        // 供外部调用
        public void OpenTaskManager() => _bizHelper.OpenTaskManager();
        public void OpenSettings(string? page = null) => _bizHelper.OpenSettings(page);
        public void OpenTrafficHistory() => _bizHelper.OpenTrafficHistory();

        // ==== 任务栏显示 ====
        private TaskbarForm? _taskbar;

        public void ToggleTaskbar(bool show)
        {
            if (show)
            {
                if (_taskbar != null && !_taskbar.IsDisposed)
                {
                    if (_taskbar.TargetDevice != _cfg.TaskbarMonitorDevice)
                    {
                        _taskbar.Close();
                        _taskbar.Dispose();
                        _taskbar = null;
                    }
                }

                if (_taskbar == null || _taskbar.IsDisposed)
                {
                    if (_ui != null)
                    {
                        _taskbar = new TaskbarForm(_cfg, _ui, this);
                        _taskbar.Show();
                    }
                }
                else
                {
                    if (!_taskbar.Visible)
                    {
                        _taskbar.Show();
                        _taskbar.ReloadLayout();
                    }
                }
            }
            else
            {
                if (_taskbar != null)
                {
                    _taskbar.Close();
                    _taskbar.Dispose();
                    _taskbar = null;
                }
            }
        }

        // ========== 构造函数 ==========
        public MainForm()
        {
            LanguageManager.Load(_cfg.Language);
            Icon = Properties.Resources.AppIcon;
            _cfg.SyncToLanguage();

            // 1. 初始化业务
            // ★★★ Fix: 初始化全局 DPI 缩放系数，防止未打开设置面板时弹窗排版异常 ★★★
            UIUtils.ScaleFactor = this.DeviceDpi / 96f;
            SlimMonitor.UI.Controls.UIFonts.ScreenFactor = AdaptiveAppearance.TextFactor(Screen.FromPoint(_cfg.Position).WorkingArea, UIUtils.ScaleFactor);

            TrafficLogger.Load();

            _ui = new UIController(_cfg, this);

            // 5. 设置背景色 (这是关键！解耦时漏掉了这行，导致背景是系统默认色而非透明或皮肤色)
            BackColor = ThemeManager.ParseColor(ThemeManager.Current.Color.Background);

            // 2. 初始化双助手
            _winHelper = new MainFormWinHelper(this);
            
            //资源管理器重启监听
            _wmTaskbarCreated = MainFormWinHelper.RegisterTaskbarCreatedMessage();
            if (IsHandleCreated) MainFormWinHelper.AllowTaskbarMessage(Handle, _wmTaskbarCreated);

            // ★★★ 关键修复：补全 SetStyle 调用，开启透明支持 ★★★
            // 原始代码中这里调用了 SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            // 解耦时漏掉了这一行，导致背景无法透明，显示为黑色或系统默认色
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            DoubleBuffered = true;
            _winHelper.InitializeStyle(_cfg.TopMost, _cfg.ClickThrough);

            Opacity = Math.Clamp(_cfg.Opacity, 0.1, 1.0);
            _bizHelper = new MainFormBizHelper(this, _cfg, _ui, _winHelper);
            _bizHelper.Initialize();

            _displayTimer.Tick += (_, _) =>
            {
                _displayTimer.Stop();
                if (_rebuildTaskbar && _cfg.ShowTaskbar) { ToggleTaskbar(false); ToggleTaskbar(true); }
                _rebuildTaskbar = false;
                _bizHelper.RestorePos();
                _ui?.DisplayChanged();
                RefreshTopMost(true);
            };

            _updates.Tick += CheckForUpdates;
            // 3. 事件绑定
            BindEvents();
        }

        internal void ScheduleUpdates()
        {
            _updates.Stop();
            if (!_cfg.CheckUpdates || Settings.GlobalBlockSave) return;
            var due = ReleaseUpdates.UntilNext(_cfg.LastUpdateCheckUtc, DateTime.UtcNow);
            _updates.Interval = (int)Math.Max(15000, due.TotalMilliseconds);
            _updates.Start();
        }

        private async void CheckForUpdates(object? sender, EventArgs e)
        {
            _updates.Stop();
            if (!_cfg.CheckUpdates || IsDisposed) return;
            if (ReleaseUpdates.UntilNext(_cfg.LastUpdateCheckUtc, DateTime.UtcNow) > TimeSpan.Zero)
            {
                ScheduleUpdates();
                return;
            }
            try
            {
                var result = await ReleaseUpdates.CheckAsync(_lifetime.Token);
                if (IsDisposed || !_cfg.CheckUpdates || _lifetime.IsCancellationRequested) return;
                _updates.Interval = 24 * 60 * 60 * 1000;
                _updates.Start();
                if (result.Tag is not string tag) return;
                ReleaseUpdates.Remember(_cfg, tag);
                if (ReleaseUpdates.Available(_cfg) != null) _bizHelper.NotifyUpdate(tag);
            }
            catch (Exception ex) { DiagnosticsLog.Write("UpdateCheck", ex); }
        }

        private void BindEvents()
        {
            // 拖拽
            MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (_bizHelper.IsHidden) _bizHelper.ForceShow();
                    _ui?.SetDragging(true);
                    _bizHelper.IsDragging = true;
                    _dragOffset = PointToClient(Cursor.Position);
                }
            };
            MouseMove += (_, e) =>
            {
                if (_bizHelper.IsDragging && e.Button == MouseButtons.Left)
                    _bizHelper.DragTo(Cursor.Position, _dragOffset);
            };
            MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _ui?.SetDragging(false);
                    _bizHelper.IsDragging = false;
                    _bizHelper.SavePos();
                    _ui?.DisplayChanged();
                }
            };

            MouseCaptureChanged += (_, _) =>
            {
                if (!Capture && _bizHelper.IsDragging)
                {
                    _bizHelper.IsDragging = false;
                    _ui?.SetDragging(false);
                    _bizHelper.SavePos();
                    _ui?.DisplayChanged();
                }
            };

            // 双击
            this.DoubleClick += (_, __) => _bizHelper.HandleDoubleClick();
            
            // DPI / Resize
            this.Resize += (_, __) => _winHelper.ApplyRoundedCorners();
            this.VisibleChanged += (_, __) => { if (Visible) _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true); };
            HandleCreated += (_, _) =>
            {
                _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true);
                MainFormWinHelper.AllowTaskbarMessage(Handle, _wmTaskbarCreated);
                if (_started) RegisterOverlayHotkey();
            };
            HandleDestroyed += (_, _) => _hotkey.Release();
        }

        private bool _started;

        private void RegisterOverlayHotkey()
        {
            if (!TryHotkey(_cfg.OverlayHotkey))
                ShowNotification("SlimMonitor", LanguageManager.T("Editor.ShortcutBusy"), ToolTipIcon.Warning);
        }

        public void ShowMainWindow()
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            _cfg.HideMainForm = false;
            if (_cfg.HideTrayIcon) HideTrayIcon();
            _cfg.Save();

            _bizHelper.ForceShow();
            _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true);
            _bizHelper.RebuildMenus();
        }

        public void HideMainWindow()
        {
            this.Hide();
            _cfg.HideMainForm = true;
            if (_cfg.HideTrayIcon && (!_cfg.ShowTaskbar || _cfg.TaskbarClickThrough)) ShowTrayIcon();
            _cfg.Save();
            _bizHelper.RebuildMenus();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && _hotkey.Matches(m.WParam)) // WM_HOTKEY
            {
                if (_winHelper.CanInteract)
                {
                    if (Visible && !DockedAway) HideMainWindow();
                    else ShowMainWindow();
                }
                return;
            }
            if (_wmTaskbarCreated != 0 && m.Msg == _wmTaskbarCreated) _rebuildTaskbar = true;

            const int WM_POWERBROADCAST = 0x0218, PBT_APMRESUMEAUTOMATIC = 18;
            if (m.Msg == WM_DISPLAYCHANGE || (m.Msg == _wmTaskbarCreated && _wmTaskbarCreated != 0) ||
                (m.Msg == WM_POWERBROADCAST && m.WParam == PBT_APMRESUMEAUTOMATIC))
            {
                _displayTimer.Stop();
                _displayTimer.Interval = _rebuildTaskbar ? 3000 : 600;
                _displayTimer.Start();
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            _ui?.Render(e.Graphics);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            UIUtils.ScaleFactor = e.DeviceDpiNew / 96f;
            SlimMonitor.UI.Controls.UIFonts.ScreenFactor = AdaptiveAppearance.TextFactor(Screen.FromControl(this).WorkingArea, UIUtils.ScaleFactor);
            _ui?.ApplyTheme(_cfg.Skin, retainData: true);
            _winHelper.ApplyRoundedCorners();
            this.Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartOverlay();
        }

        internal void StartHidden()
        {
            _ = Handle;
            StartOverlay();
        }

        private void StartOverlay()
        {
            if (_started) return;
            _started = true;
            if (_cfg.AutoStart && !Settings.GlobalBlockSave) BeginInvoke(VerifyAutoStart);
            ScheduleUpdates();
            RegisterOverlayHotkey();
            
            // 恢复可见性
            if (_cfg.HideMainForm)
            {
                Hide();
                if (_cfg.HideTrayIcon && (!_cfg.ShowTaskbar || _cfg.TaskbarClickThrough)) ShowTrayIcon();
            }
            
            this.Update();
            
            // 恢复位置
            _bizHelper.RestorePos();
            _ui?.DisplayChanged();

            _winHelper.ApplyRoundedCorners();
            _bizHelper.KeepVisible(3.0); // 启动保护期

            if (_cfg.ShowTaskbar) ToggleTaskbar(true);

        }

        private async void VerifyAutoStart()
        {
            if (Environment.ProcessPath is not string path || !_cfg.AutoStart) return;
            try
            {
                bool enabled = await Task.Run(() => AutoStart.RestoreInstalled(path));
                if (!enabled && !IsDisposed && _cfg.AutoStart) { _cfg.AutoStart = false; _cfg.Save(); }
            }
            catch (Exception ex) { DiagnosticsLog.Write("Startup", ex); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _lifetime.Cancel();
            _displayTimer.Dispose();
            _updates.Dispose();
            _cfg.Save();
            TrafficLogger.Save(); 
            _hotkey.Release();
            
            base.OnFormClosed(e);
            
            _ui?.Dispose();
            _bizHelper.Dispose();
        }
    }
}
