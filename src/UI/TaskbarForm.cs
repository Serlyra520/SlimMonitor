using SlimMonitor.Core;
using SlimMonitor.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using static SlimMonitor.UI.Helpers.NativeMethods;

namespace SlimMonitor
{
    public class TaskbarForm : Form
    {
        private readonly Settings _cfg;
        private readonly UIController _ui;
        private readonly MainForm _mainForm;
        private readonly System.Windows.Forms.Timer _timer = new();

        // ★★★ 双助手架构 ★★★
        private readonly TaskbarWinHelper _winHelper;
        private readonly TaskbarBizHelper _bizHelper;
        
        private HorizontalLayout _layout = null!;
        private List<Column>? _cols;
        private ContextMenuStrip? _currentMenu;
        private long _nextThemeCheck;
        private long _lastFindHandleTime = -2000;
        private Size _layoutSize;
        private int _layoutDpi;
        private readonly TaskbarTooltipHelper _tooltipHelper;
        
        // 公开属性
        public string TargetDevice { get; private set; } = "";

        // 判断菜单是否打开
        public bool IsMenuOpen => _currentMenu != null && !_currentMenu.IsDisposed && _currentMenu.Visible;
        
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_LBUTTONDBLCLK = 0x0203;

        public TaskbarForm(Settings cfg, UIController ui, MainForm mainForm)
        {
            _cfg = cfg;
            _ui = ui;
            _mainForm = mainForm;
            TargetDevice = _cfg.TaskbarMonitorDevice;


            // 初始化组件
            _winHelper = new TaskbarWinHelper(this);
            _bizHelper = new TaskbarBizHelper(this, _cfg, _winHelper);

            // 窗体属性
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ControlBox = false;
            TopMost = false;
            DoubleBuffered = true;

            ReloadLayout();

            _bizHelper.FindHandles();
            
            _bizHelper.AttachToTaskbar();
            HandleCreated += (_, _) => _winHelper.ApplyLayeredStyle(_bizHelper.TransparentKey, _cfg.TaskbarClickThrough);
            _winHelper.ApplyLayeredStyle(_bizHelper.TransparentKey, _cfg.TaskbarClickThrough);

            _ui.TaskbarUpdated += UpdateReadings;
            _timer.Tick += (_, __) => Tick();
            _timer.Start();

            // 鼠标悬浮提示初始化
            _tooltipHelper = new TaskbarTooltipHelper(this, _cfg, _ui, _bizHelper);
            Shown += (_, _) => Tick();

            Tick();
        }

        public void ReloadLayout()
        {
            _timer.Interval = 1000;
            _cols = _ui.GetTaskbarColumns();
            _layout = new HorizontalLayout(ThemeManager.Current, 300, LayoutMode.Taskbar, _cfg, this);
            _layoutSize = Size.Empty;
            _layoutDpi = 0;
            _nextThemeCheck = 0;
            if (!Visible) _bizHelper.CheckTheme(true);

            // 更新悬浮窗模式 (支持热切换)
            _tooltipHelper?.ReloadMode();

            if (_bizHelper.IsTaskbarValid()) Tick();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _ui.TaskbarUpdated -= UpdateReadings;
                _winHelper?.RestoreTaskbar();
                _timer.Stop();
                _timer.Dispose();
                _currentMenu?.Dispose();
                _tooltipHelper?.Dispose();
                _renderer.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            // [Fix] 兼容性修复：在 Win11 25H2 + StartAllBack 环境下，
            // 右键事件会穿透到原生任务栏。
            // 因此不再区分系统版本，统一拦截右键按下和抬起消息。
            if (m.Msg == WM_RBUTTONDOWN)
            {
                return; // 吞掉按下事件，防止穿透
            }

            if (m.Msg == WM_RBUTTONUP)
            {
                this.BeginInvoke(new Action(ShowContextMenu));
                return; 
            }

            // [Fix] 强制拦截双击事件
            // 当悬浮窗(Tooltip)显示时，WinForms 的标准双击事件可能因为焦点/激活状态的微妙变化而失效。
            // 这里直接在消息层处理 WM_LBUTTONDBLCLK，确保双击动作始终能被触发。
            if (m.Msg == WM_LBUTTONDBLCLK)
            {
                _tooltipHelper.Hide();
                _bizHelper.HandleDoubleClick(_mainForm, _ui);
                return;
            }

            base.WndProc(ref m);
        }

        private void ShowContextMenu()
        {
            if (IsDisposed || IsMenuOpen) return;
            _currentMenu?.Dispose();

            _currentMenu = MenuManager.Build(_mainForm, _cfg, _ui, "Taskbar");
            
            TaskbarWinHelper.ActivateWindow(this.Handle);
            _currentMenu.Show(Cursor.Position);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
            {
                _tooltipHelper.Hide();
                _bizHelper.HandleDoubleClick(_mainForm, _ui);
            }
        }

        private void Tick()
        {
            // [Fix] 周期性检查句柄，防止 Explorer 重启后句柄失效
            // 优化：仅在重试期或句柄无效时调用 FindHandles，且限制调用频率
            bool isHandleInvalid = !_bizHelper.IsTaskbarValid();
            
            // 如果处于重试期，或者句柄无效且距离上次查找超过2秒(防止无Explorer时高频空转)
            if (isHandleInvalid && Environment.TickCount64 - _lastFindHandleTime >= 2000)
            {
                _bizHelper.FindHandles();
                _lastFindHandleTime = Environment.TickCount64;
            }

            if (!_bizHelper.IsTaskbarValid()) return;
            _bizHelper.UpdateTaskbarRect();
            if (_cols == null || _cols.Count == 0) return;
            bool resized = _layoutSize != _bizHelper.Rect.Size || _layoutDpi != _bizHelper.TaskbarDpi;
            if (resized) BuildLayout();
            _bizHelper.UpdatePlacement(Width);
            if (Visible && !IsMenuOpen && (resized || Environment.TickCount64 >= _nextThemeCheck))
            {
                bool force = resized || _nextThemeCheck == 0;
                _nextThemeCheck = Environment.TickCount64 + 5000;
                _bizHelper.CheckTheme(force);
            }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            if (!IsDisposed && _layout != null) ReloadLayout();
        }

        private readonly TaskbarRenderer _renderer = new();

        private void BuildLayout()
        {
            if (_cols == null || _cols.Count == 0) return;
            _layoutSize = _bizHelper.Rect.Size;
            int dpi = _bizHelper.TaskbarDpi;
            if (dpi != _layoutDpi)
            {
                _layoutDpi = dpi;
                _layout = new HorizontalLayout(ThemeManager.Current, 300, LayoutMode.Taskbar, _cfg, this, dpi);
            }
            bool vertical = _bizHelper.IsVertical();
            float factor = _cfg.SmartStyle
                ? AdaptiveAppearance.TextFactor(Screen.FromRectangle(_bizHelper.Rect).WorkingArea, dpi / 96f) : 1;
            int rowHeight = vertical ? int.MaxValue : _cfg.TaskbarSingleLine
                ? _bizHelper.Height : _bizHelper.Height / 2 - Math.Max(0, _cfg.GetStyle().VOff);
            var font = _renderer.ReloadStyle(_cfg, factor, rowHeight);
            if (vertical) _bizHelper.BuildVerticalLayout(_cols, font);
            else
            {
                _layout.Build(_cols, _bizHelper.Height, font);
                Size = new Size(_layout.PanelWidth, _bizHelper.Height);
            }
            Invalidate();
        }

        private void UpdateReadings(bool changed)
        {
            var next = _ui.GetTaskbarColumns();
            if (next != _cols || (next.Count > 0 && !_bizHelper.IsVertical() && _layout.NeedsLayout()))
            {
                _cols = next;
                BuildLayout();
                _bizHelper.UpdatePlacement(Width);
                changed = next.Count == 0;
            }
            _tooltipHelper.UpdateContent();
            if (changed) Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(_bizHelper.Background);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_cols == null) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            _renderer.Render(g, _cols, _bizHelper.LastIsLightTheme, _cfg.SmartStyle ? _bizHelper.TooltipTheme : null);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE (防止点击激活窗口，避免抢占焦点)
                if (_cfg != null && _cfg.TaskbarClickThrough)
                {
                    cp.ExStyle |= WS_EX_TRANSPARENT;
                }
                return cp;
            }
        }
    }
}
