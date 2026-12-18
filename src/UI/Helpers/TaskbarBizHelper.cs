using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SlimMonitor.src.Core;
using static SlimMonitor.src.UI.Helpers.TaskbarWinHelper;

namespace SlimMonitor.src.UI.Helpers
{
    /// <summary>
    /// 任务栏业务助手 (Business Helper)
    /// 职责：布局计算、位置定位、主题检测、菜单与双击逻辑
    /// </summary>
    public class TaskbarBizHelper
    {
        private readonly Form _form;
        private readonly Settings _cfg;
        private readonly TaskbarWinHelper _winHelper;
        
        private Rectangle _taskbarRect = Rectangle.Empty;
        private int _taskbarHeight = 32;
        private IntPtr _hTaskbar = IntPtr.Zero;
        private IntPtr _hTray = IntPtr.Zero;
        private bool _isWin11;
        
        // 样式相关
        private bool _lastIsLightTheme = false;
        private int _themeVersion;
        private AdaptiveAppearance.Style? _style;
        private Theme? _tooltipTheme;
        internal double TooltipOpacity => _cfg.SmartStyle ? _style?.Opacity ?? .95 : _cfg.Opacity;
        internal Theme TooltipTheme
        {
            get
            {
                var theme = ThemeManager.Current;
                if (!_cfg.SmartStyle) return theme;
                if (_tooltipTheme?.Layout != theme.Layout)
                    _tooltipTheme = AdaptiveAppearance.Palette(theme, _style ?? AdaptiveAppearance.Select(_lastIsLightTheme ? 1 : 0, 0));
                return _tooltipTheme;
            }
        }
        internal Color Background => _style is { Backdrop: true } ? ThemeManager.ParseColor(TooltipTheme.Color.Background) : _transparentKey;
        private Color _transparentKey = Color.Black;

        public int Height => _taskbarHeight;
        public Rectangle Rect => _taskbarRect;
        public IntPtr HandleTaskbar => _hTaskbar;
        public Color TransparentKey => _transparentKey;
        public bool LastIsLightTheme => _lastIsLightTheme;

        public TaskbarBizHelper(Form form, Settings cfg, TaskbarWinHelper winHelper)
        {
            _form = form;
            _cfg = cfg;
            _winHelper = winHelper;
            _isWin11 = Environment.OSVersion.Version >= new Version(10, 0, 22000);
        }

        // =================================================================
        // 样式与主题
        // =================================================================
        public async void CheckTheme(bool force = false)
        {
            int version = ++_themeVersion;
            AdaptiveAppearance.Style? style = null;
            if (_cfg.SmartStyle && _form.Visible && _form.IsHandleCreated)
            {
                var bounds = _form.RectangleToScreen(_form.ClientRectangle);
                var taskbar = _taskbarRect;
                if (bounds.IntersectsWith(taskbar))
                {
                    style = await AdaptiveAppearance.DetectAsync(bounds, taskbar, _style);
                    if (_form.IsDisposed || _form.Disposing || version != _themeVersion || !_cfg.SmartStyle ||
                        taskbar != _taskbarRect || !_form.Visible || bounds != _form.RectangleToScreen(_form.ClientRectangle)) return;
                    if (style == null && !force) return;
                }
            }
            bool light = style?.Light ?? _winHelper.IsSystemLightTheme();
            if (!force && light == _lastIsLightTheme && style == _style) return;
            _lastIsLightTheme = light;
            _style = style;
            _tooltipTheme = null;

            if (_cfg.TaskbarCustomStyle && !_cfg.SmartStyle)
            {
                try 
                {
                    Color customColor = ColorTranslator.FromHtml(_cfg.TaskbarColorBg);
                    if (customColor.R == customColor.G && customColor.G == customColor.B)
                    {
                        int r = customColor.R;
                        int g = customColor.G;
                        int b = customColor.B;
                        if (b >= 255) b = 254; else b += 1;
                        _transparentKey = Color.FromArgb(r, g, b);
                    }
                    else
                    {
                        _transparentKey = customColor;
                    }
                } 
                catch { _transparentKey = Color.Black; }
            }
            else
            {
                if (light) _transparentKey = Color.FromArgb(210, 210, 211);
                else _transparentKey = Color.FromArgb(40, 40, 41);       
            }

            _winHelper.ApplyLayeredStyle(_transparentKey, _cfg.TaskbarClickThrough);
        }

        // =================================================================
        // 布局与定位
        // =================================================================
        public void FindHandles()
        {
            var handles = _winHelper.FindHandles(_cfg.TaskbarMonitorDevice);
            _hTaskbar = handles.hTaskbar;
            _hTray = handles.hTray;
        }

        public bool IsTaskbarValid()
        {
            if (_hTaskbar == IntPtr.Zero) return false;
            return TaskbarWinHelper.IsWindow(_hTaskbar);
        }

        public void AttachToTaskbar()
        {
            if (_hTaskbar == IntPtr.Zero) FindHandles();
            if (_hTaskbar == IntPtr.Zero) return;
            _winHelper.AttachToTaskbar(_hTaskbar);
        }

        public void UpdateTaskbarRect()
        {
            _taskbarRect = _winHelper.GetTaskbarRect(_hTaskbar, _cfg.TaskbarMonitorDevice);
            _taskbarHeight = Math.Max(24, _taskbarRect.Height);
        }

        public bool IsVertical()
        {
            return _taskbarRect.Height > _taskbarRect.Width;
        }

        public void UpdatePlacement(int panelWidth)
        {
            if (_hTaskbar == IntPtr.Zero) return;

            bool vertical = IsVertical();
            if (_winHelper.UsesInternalLayout)
            {
                _winHelper.SetPosition(_hTaskbar, 0, 0, vertical ? _taskbarRect.Width : panelWidth,
                    vertical ? _form.Height : _taskbarHeight, _cfg.TaskbarManualOffset, _cfg.TaskbarAlignLeft);
                return;
            }

            Rectangle tray = default;
            bool hasTray = _hTray != IntPtr.Zero && _winHelper.GetWindowRectWrapper(_hTray, out tray);
            if (vertical)
            {
                int limit = hasTray && tray.Top >= _taskbarRect.Top && tray.Bottom <= _taskbarRect.Bottom
                    ? tray.Top : _taskbarRect.Bottom;
                int top = Math.Max(_taskbarRect.Top, limit - _form.Height - _cfg.TaskbarManualOffset - 6);
                _winHelper.SetPosition(_hTaskbar, _taskbarRect.Left, top, _taskbarRect.Width, _form.Height);
                return;
            }

            var (centered, widgetWidth) = TaskbarWinHelper.GetOptions();
            int left;
            if (centered && _cfg.TaskbarAlignLeft)
                left = _taskbarRect.Left + 6 + Math.Max(0, widgetWidth + _cfg.TaskbarManualOffset);
            else
            {
                int limit = hasTray ? tray.Left - 6 : _taskbarRect.Right - 10 - (_isWin11 ? 90 : 0);
                left = limit - panelWidth - _cfg.TaskbarManualOffset - (centered ? 0 : widgetWidth);
            }
            _winHelper.SetPosition(_hTaskbar, left, _taskbarRect.Top, panelWidth, _taskbarHeight);
        }

        public void BuildVerticalLayout(List<Column> cols, Font font)
        {
            var s = _cfg.GetStyle(); 
            
            int w = _taskbarRect.Width;
            if (w < 20) w = 60; 

            int itemHeight = (int)(s.Size * 1.5f + 6); 
            itemHeight = Math.Max(20, _cfg.SmartStyle ? font.Height + 4 : itemHeight);

            int margin = Math.Max(0, s.Inner / 2);
            int contentWidth = w - (margin * 2);

            int y = 0;
            foreach (var col in cols)
            {
                col.Bounds = Rectangle.Empty;
                col.BoundsTop = Rectangle.Empty;
                col.BoundsBottom = Rectangle.Empty;

                if (col.Top != null)
                {
                    col.BoundsTop = new Rectangle(margin, y, contentWidth, itemHeight);
                    y += itemHeight;
                }

                if (col.Bottom != null)
                {
                    col.BoundsBottom = new Rectangle(margin, y, contentWidth, itemHeight);
                    y += itemHeight;
                }

                if (col.Top != null && col.Bottom == null)
                {
                    col.Bounds = col.BoundsTop;
                }

                y += s.VOff;
            }
            _form.Width = w;
            _form.Height = y;
        }

        // =================================================================
        // 交互动作
        // =================================================================
        public void HandleDoubleClick(MainForm mainForm, UIController ui)
        {
            switch (_cfg.TaskbarDoubleClickAction)
            {
                case 1: try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskmgr") { UseShellExecute = true }); } catch { } break;
                case 2: 
                    foreach (Form f in Application.OpenForms) { if (f is SettingsForm) { f.Activate(); return; } }
                    new SettingsForm(_cfg, ui, mainForm).Show(); 
                    break;
                case 3: 
                    foreach (Form f in Application.OpenForms) { if (f is TrafficHistoryForm) { f.Activate(); return; } }
                    new TrafficHistoryForm(_cfg).Show(); 
                    break;
                case 0: 
                default:
                    if (mainForm.Visible) mainForm.HideMainWindow(); else mainForm.ShowMainWindow();
                    break;
            }
        }
    }
}
