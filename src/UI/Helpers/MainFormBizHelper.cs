using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SlimMonitor.Core;
using SlimMonitor.Core.Actions;
using SlimMonitor.SystemServices;

namespace SlimMonitor.UI.Helpers
{
    /// <summary>
    /// 主窗口业务助手 (Business Helper)
    /// 职责：自动隐藏、托盘交互、快捷动作、启动流程、布局切换
    /// </summary>
    public class MainFormBizHelper : IDisposable
    {
        private readonly Form _form;
        private readonly Settings _cfg;
        private readonly UIController _ui;
        private readonly MainFormWinHelper _winHelper;
        private readonly NotifyIcon _tray;

        // 自动隐藏相关
        private System.Windows.Forms.Timer? _autoHideTimer;
        private System.Windows.Forms.Timer? _topMostTimer;
        private const int IdlePoll = 90;
        private const int SlideMs = 150;
        private Point _shown, _from, _to;
        private long _slideStart, _leaveAt, _keepVisibleUntil;
        private bool _moving, _isHidden;
        public bool IsHidden => _isHidden || _moving;
        private int SnapDistance => Math.Max(6, _form.DeviceDpi / 10);

        public bool IsDragging { get; set; } = false;

        public MainFormBizHelper(Form form, Settings cfg, UIController ui, MainFormWinHelper winHelper)
        {
            _form = form;
            _cfg = cfg;
            _ui = ui;
            _winHelper = winHelper;
            _tray = new NotifyIcon();
        }

        public void Initialize()
        {
            InitTray();
            if (_cfg.AutoHide) StartTimer();
            StartTopMostTimer();
        }

        // =================================================================
        // 自动隐藏逻辑
        // =================================================================
        public void StartTimer()
        {
            _autoHideTimer ??= new System.Windows.Forms.Timer { Interval = IdlePoll };
            _autoHideTimer.Tick -= AutoHideTick;
            _autoHideTimer.Tick += AutoHideTick;
            _autoHideTimer.Start();
        }

        public void StopTimer()
        {
            _autoHideTimer?.Stop();
            if (IsHidden) ForceShow();
        }

        public void KeepVisible(double seconds) => _keepVisibleUntil = Environment.TickCount64 + (long)(seconds * 1000);

        public void ForceShow()
        {
            if (IsHidden) _form.Location = _shown;
            CancelSlide();
            ClampToScreen(force: true);
            KeepVisible(3);
        }

        private void CancelSlide()
        {
            _moving = _isHidden = false;
            _leaveAt = 0;
            if (_autoHideTimer != null) _autoHideTimer.Interval = IdlePoll;
        }

        public void DragTo(Point cursor, Point grab)
        {
            var pos = new Point(cursor.X - grab.X, cursor.Y - grab.Y);
            if (_cfg.SnapToEdges)
                pos = OverlayDock.Snap(new Rectangle(pos, _form.Size), Screen.FromPoint(cursor).WorkingArea, SnapDistance);
            if (_form.Location != pos) _form.Location = pos;
        }

        private void Slide(Point target, bool hide, long now)
        {
            _from = _form.Location;
            _to = target;
            _slideStart = now;
            _moving = SystemInformation.IsMenuAnimationEnabled && _from != target;
            _isHidden = hide;
            _leaveAt = 0;
            _autoHideTimer!.Interval = _moving ? 15 : IdlePoll;
            if (!_moving) _form.Location = target;
        }

        public void StartTopMostTimer()
        {
            _topMostTimer ??= new System.Windows.Forms.Timer();
            _topMostTimer.Tick -= TopMostTick;
            _topMostTimer.Tick += TopMostTick;
            _topMostTimer.Interval = Math.Clamp(_cfg.OverlayRecoverySeconds, 1, 60) * 1000;
            _topMostTimer.Enabled = _cfg.TopMost && _cfg.OverlayRecoverySeconds > 0;
        }

        private long _lastRepair;
        private void TopMostTick(object? sender, EventArgs e)
        {
            if (!_cfg.TopMost || _cfg.HideMainForm || !_winHelper.CanInteract ||
                IsDragging || _form.ContextMenuStrip?.Visible == true) return;

            if (!_form.Visible) _form.Show();
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            if (!IsHidden && !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(_form.Bounds)))
                RestorePos();

            if (_winHelper.FullscreenForeground()) return;
            if (!_winHelper.IsTopMostStyleApplied()) _winHelper.RefreshTopMost(true);
            else if (_winHelper.IsCovered() &&
                (_lastRepair == 0 || Environment.TickCount64 - _lastRepair >= 10000))
            {
                _lastRepair = Environment.TickCount64;
                _winHelper.RefreshTopMost(true);
            }
        }

        private void AutoHideTick(object? sender, EventArgs e)
        {
            if (!_cfg.AutoHide || !_form.Visible || !_winHelper.CanInteract || IsDragging || _form.ContextMenuStrip?.Visible == true)
            {
                _leaveAt = 0;
                return;
            }
            long now = Environment.TickCount64;
            var mouse = Cursor.Position;
            bool inside = _form.Bounds.Contains(mouse);
            if (_isHidden && inside) Slide(_shown, false, now);
            if (_moving)
            {
                double progress = (now - _slideStart) / (double)SlideMs;
                _form.Location = OverlayDock.Interpolate(_from, _to, progress);
                if (progress >= 1)
                {
                    _moving = false;
                    _autoHideTimer!.Interval = IdlePoll;
                    if (!_isHidden) KeepVisible(.35);
                }
                return;
            }
            if (_isHidden || inside || now < _keepVisibleUntil)
            {
                _leaveAt = 0;
                return;
            }
            if (_leaveAt == 0) _leaveAt = now;
            if (now - _leaveAt < 220) return;
            var area = Screen.FromControl(_form).WorkingArea;
            if (Math.Min(Math.Min(Math.Abs(_form.Left - area.Left), Math.Abs(_form.Right - area.Right)),
                Math.Min(Math.Abs(_form.Top - area.Top), Math.Abs(_form.Bottom - area.Bottom))) > SnapDistance) return;
            var target = OverlayDock.Target(_form.Bounds, area, Screen.AllScreens.Select(s => s.Bounds),
                SnapDistance, Math.Max(4, _form.DeviceDpi / 20));
            if (target.Edge == DockEdge.None) return;
            _shown = _form.Location;
            Slide(target.Hidden, true, now);
        }

        // =================================================================
        // 托盘管理
        // =================================================================
        private void InitTray()
        {
            try { _tray.Icon = Properties.Resources.AppIcon ?? _form.Icon; } catch { _tray.Icon = _form.Icon; }
            _tray.Text = "SlimMonitor";
            _tray.BalloonTipClicked += (_, _) =>
            {
                if (_updateTip) SystemActions.OpenUrl(ReleaseUpdates.Releases);
                _updateTip = false;
            };
            _tray.BalloonTipClosed += (_, _) => _updateTip = false;
            _tray.Visible = !_cfg.HideTrayIcon;

            RebuildMenus();

            _tray.MouseUp += (_, e) => 
            {
                if (e.Button == MouseButtons.Right)
                {
                    MainFormWinHelper.ActivateWindow(_form.Handle);
                    _form.ContextMenuStrip?.Show(Cursor.Position);
                }
            };
            
            _tray.MouseDoubleClick += (_, e) => 
            {
                if (e.Button == MouseButtons.Left) 
                {
                    if (_form.Visible) ((MainForm)_form).HideMainWindow();
                    else ((MainForm)_form).ShowMainWindow();
                }
            };
        }

        public void RebuildMenus()
        {
            if (_form.ContextMenuStrip != null)
            {
                _form.ContextMenuStrip.Dispose();
                _form.ContextMenuStrip = null;
            }
            _form.ContextMenuStrip = MenuManager.Build((MainForm)_form, _cfg, _ui);

        }

        private bool _updateTip;
        internal void NotifyUpdate(string tag)
        {
            if (_form.ContextMenuStrip?.Visible != true) RebuildMenus();
            if (!_tray.Visible) return;
            _updateTip = true;
            _tray.ShowBalloonTip(8000, "SlimMonitor " + tag, LanguageManager.T("Updates.Tip"), ToolTipIcon.Info);
        }

        public void ShowNotification(string title, string text, ToolTipIcon icon)
        {
            _updateTip = false;
            if (_tray.Visible) _tray.ShowBalloonTip(5000, title, text, icon);
        }

        public void SetTrayVisible(bool visible) => _tray.Visible = visible;

        // =================================================================
        // 布局切换与位置管理
        // =================================================================
        public void ToggleLayoutMode()
        {
            _form.SuspendLayout();
            try
            {
                // 记录旧模式
                if (IsHidden) ForceShow();
                bool oldMode = _cfg.HorizontalMode;
                
                _cfg.UseCanvas = !_cfg.UseCanvas;
                HardwareMonitor.Instance?.RefreshHardwareConfig();
                _cfg.Save();
                
                // ★ 统一使用 AppActions，传入旧模式以触发自动居中
                Core.Actions.AppActions.ApplyThemeAndLayout(_cfg, _ui, (MainForm)_form, oldMode);
            }
            finally
            {
                _form.ResumeLayout(true);
            }
        }

        public void SavePos()
        {
            if (IsHidden) return;
            ClampToScreen(force: false);
            var center = new Point(_form.Left + _form.Width / 2, _form.Top + _form.Height / 2);
            var scr = Screen.FromPoint(center);

            _cfg.ScreenDevice = scr.DeviceName;
            _cfg.Position = new Point(_form.Left, _form.Top);
            _cfg.Save(background: true);
        }

        public void RestorePos()
        {
            var saved = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _cfg.ScreenDevice);
            var area = (saved ?? Screen.FromControl(_form)).WorkingArea;
            var pos = _cfg.Position;
            if (pos == new Point(-1, -1) || (saved == null && !area.IntersectsWith(new Rectangle(pos, _form.Size))))
                pos = new Point(area.Right - _form.Width - UIUtils.S(50), area.Top + (area.Height - _form.Height) / 2);

            CancelSlide();
            SetSafeLocation(area, pos.X, pos.Y);
            KeepVisible(3);
        }

        public void ClampToScreen(bool force = false)
        {
            if (!_cfg.ClampToScreen && !force) return;

            SetSafeLocation(Screen.FromControl(_form).WorkingArea, _form.Left, _form.Top);
        }

        private void SetSafeLocation(Rectangle area, int x, int y)
        {
            _form.Location = new Point(
                Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - _form.Width)),
                Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - _form.Height)));
        }

        // =================================================================
        // 快捷动作
        // =================================================================
        public void HandleDoubleClick()
        {
            switch (_cfg.MainFormDoubleClickAction)
            {
                case 1: OpenTaskManager(); break;
                case 2: OpenSettings(); break;
                case 3: OpenTrafficHistory(); break;
                case 0: default: ToggleLayoutMode(); break;
            }
        }

        public void OpenTaskManager()
        {
            try { Process.Start(new ProcessStartInfo("taskmgr") { UseShellExecute = true }); } catch (Exception error) { DiagnosticsLog.Write("MainFormBizHelper", error); }
        }

        public void OpenSettings(string? page = null)
        {
            if (ActivateExisting<SettingsForm>()) return;
            using var editor = new SettingsForm(_cfg, _ui, (MainForm)_form, page);
            editor.ShowDialog(_form);
        }

        private static bool ActivateExisting<T>() where T : Form
        {
            if (Application.OpenForms.OfType<T>().FirstOrDefault() is not T existing) return false;
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Activate();
            return true;
        }

        public void OpenTrafficHistory()
        {
            if (!ActivateExisting<TrafficHistoryForm>()) new TrafficHistoryForm(_cfg).Show();
        }

        // =================================================================
        public void Dispose()
        {
            _tray.Visible = false;
            _tray.Dispose();
            _autoHideTimer?.Stop();
            _autoHideTimer?.Dispose();
            _topMostTimer?.Stop();
            _topMostTimer?.Dispose();
        }
    }
}
