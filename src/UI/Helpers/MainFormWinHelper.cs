using static SlimMonitor.UI.Helpers.NativeMethods;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SlimMonitor.Core;

namespace SlimMonitor.UI.Helpers
{
    /// <summary>
    /// 主窗口底层助手 (Windows Helper)
    /// 职责：封装 Win32 API、窗口样式、圆角、穿透、透明度等底层操作
    /// </summary>
    public class MainFormWinHelper
    {
        private readonly Form _form;

        public MainFormWinHelper(Form form)
        {
            _form = form;
        }

        public void InitializeStyle(bool topMost, bool clickThrough)
        {
            _form.FormBorderStyle = FormBorderStyle.None;
            _form.ShowInTaskbar = false;
            _form.TopMost = topMost;
            ApplyRoundedCorners();
            if (clickThrough) SetClickThrough(true);

        }

        // ShowDialog 会临时禁用原生窗口，此时 WinForms 的 Enabled 仍可能为 true。
        public bool CanInteract => _form.IsHandleCreated && !_form.IsDisposed && IsWindowEnabled(_form.Handle);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr handle);

        public bool IsTopMostStyleApplied()
        {
            try
            {
                if (_form.IsDisposed || !_form.IsHandleCreated) return false;

                int ex = GetWindowLong(_form.Handle, GWL_EXSTYLE);
                return (ex & WS_EX_TOPMOST) != 0;
            }
            catch (Exception error)
            {
                DiagnosticsLog.Write("MainFormWinHelper", error);
                return false;
            }
        }

        public void RefreshTopMost(bool enabled, bool forceReinsert = false)
        {
            try
            {
                if (_form.IsDisposed || !_form.IsHandleCreated) return;

                _form.TopMost = enabled;
                uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER;

                if (enabled)
                {
                    // 仅在明确恢复/用户操作时重插 Z 序，避免定时器频繁抢其它置顶窗口。
                    if (forceReinsert)
                    {
                        SetWindowPos(_form.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
                    }
                    SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, flags);
                }
                else
                {
                    SetWindowPos(_form.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
                }
            }
            catch (Exception error) { DiagnosticsLog.Write("MainFormWinHelper", error); }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

        internal bool FullscreenForeground()
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == _form.Handle || !NativeMethods.GetWindowRect(hwnd, out var r)) return false;
            var screen = Screen.FromHandle(hwnd);
            return screen.Bounds.IntersectsWith(_form.Bounds) &&
                Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom).Contains(screen.Bounds);
        }

        public bool IsCovered()
        {
            const int GW_HWNDPREV = 3;
            const int DWMWA_CLOAKED = 14;
            var bounds = _form.Bounds;
            var window = _form.Handle;
            // 仅检查浮窗上方的窗口。限制遍历次数，避免窗口顺序在检查中变化导致循环。
            for (int i = 0; i < 32; i++)
            {
                window = GetWindow(window, GW_HWNDPREV);
                if (window == IntPtr.Zero) break;
                if (!IsWindowVisible(window) || IsIconic(window) ||
                    !NativeMethods.GetWindowRect(window, out var rect) ||
                    !bounds.IntersectsWith(Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom))) continue;
                GetWindowThreadProcessId(window, out uint pid);
                if (pid == Environment.ProcessId) continue;
                if ((GetWindowLong(window, GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0) continue;
                if ((GetWindowLong(window, -20) & WS_EX_LAYERED) != 0 &&
                    GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags) && (flags & 2) != 0 && alpha == 0) continue;
                if (DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int hidden, sizeof(int)) == 0 && hidden != 0) continue;
                return true;
            }
            return false;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        // =================================================================
        // 鼠标穿透
        // =================================================================
        public void SetClickThrough(bool enable)
        {
            try
            {
                int ex = GetWindowLong(_form.Handle, GWL_EXSTYLE);
                if (enable)
                    SetWindowLong(_form.Handle, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED);
                else
                    SetWindowLong(_form.Handle, GWL_EXSTYLE, ex & ~WS_EX_TRANSPARENT);
            }
            catch (Exception error) { DiagnosticsLog.Write("MainFormWinHelper", error); }
        }

        // =================================================================
        // 圆角处理 (Hybrid: Win11 DWM / Win10 Region)
        // =================================================================
        public void ApplyRoundedCorners()
        {
            try
            {
                bool isWin11 = Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22000;

                if (isWin11)
                {
                    _form.Region = null;
                    int preference = ThemeManager.Current.Layout.CornerRadius switch { <= 0 => 1, <= 5 => 3, _ => DWMWCP_ROUND };
                    DwmSetWindowAttribute(_form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
                    int borderColor = DWMWA_COLOR_NONE;
                    DwmSetWindowAttribute(_form.Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
                }
                else
                {
                    var t = ThemeManager.Current;
                    int r = Math.Max(0, t.Layout.CornerRadius);

                    if (r == 0)
                    {
                        _form.Region = null;
                        return;
                    }

                    using var gp = new GraphicsPath();
                    int d = Math.Min(Math.Min(_form.Width, _form.Height), 2 * Math.Min(r, 4096));
                    if (d <= 0) return;
                    gp.AddArc(0, 0, d, d, 180, 90);
                    gp.AddArc(_form.Width - d, 0, d, d, 270, 90);
                    gp.AddArc(_form.Width - d, _form.Height - d, d, d, 0, 90);
                    gp.AddArc(0, _form.Height - d, d, d, 90, 90);
                    gp.CloseFigure();

                    _form.Region?.Dispose();
                    _form.Region = new Region(gp);
                }
            }
            catch (Exception error) { DiagnosticsLog.Write("MainFormWinHelper", error); }
        }

        // =================================================================
        // Win32 API
        // =================================================================
        public static int RegisterTaskbarCreatedMessage()
        {
            return RegisterWindowMessage("TaskbarCreated");
        }

        internal static void AllowTaskbarMessage(IntPtr handle, int msg)
        {
            if (msg != 0) ChangeWindowMessageFilterEx(handle, (uint)msg, 1, IntPtr.Zero);
        }

        [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)] public static extern int RegisterWindowMessage(string lpString);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint message, uint dwFlag, IntPtr filter);

        public const uint MSGFLT_ADD = 1;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_LAYERED = 0x80000;

        public static void ActivateWindow(IntPtr handle) => SetForegroundWindow(handle);
    }
}
