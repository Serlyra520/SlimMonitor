using SlimMonitor.Core;
using SlimMonitor.UI.Helpers;
using SlimMonitor.SystemServices.InfoService;
using SlimMonitor.SystemServices;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SlimMonitor
{
    public class UIController : IDisposable
    {
        private readonly Settings _cfg;
        private readonly MainForm _form;
        private readonly HardwareMonitor _mon;
        private Dictionary<string, double?> _readings = new(), _pending = new();
        private string[] _keys = [];
        private bool _dashboard, _battery, _paintPending;
        private (bool, bool) _power;
        private (float, float) _capacity;
        internal MonitorLog Log { get; } = new();
        private readonly HardwareCalibration _calibration = new();
        internal event Action<bool>? TaskbarUpdated;

        private double? ReadOnce(string key) => _readings.GetValueOrDefault(key);

        private void Sample(string[] keys)
        {
            _mon.UpdateAll();
            _pending.Clear();
            foreach (string key in keys)
                _pending[key] = _mon.Get(key);
        }

        private readonly AdaptiveAppearance _appearance;
        private (float Scale, float Text) _sizing;

        private (float Scale, float Text) CurrentSizing() =>
            AdaptiveAppearance.Sizing(_cfg, Screen.FromControl(_form).WorkingArea, _form.DeviceDpi / 96f);

        internal void DisplayChanged()
        {
            if (CurrentSizing() != _sizing)
            {
                ApplyTheme(_cfg.Skin, true);
                MainForm.EnsureVisibleAndSavePos();
            }
            else
            {
                _layoutDirty = true;
                Arrange();
                _appearance.Reset();
            }
        }

        private readonly System.Windows.Forms.Timer _timer;

        private UILayout _layout;
        private bool _layoutDirty = true;
        private bool _dragging = false;

        private Dictionary<string, MetricItem> _canvasValues = new();
        private List<GroupLayoutInfo> _groups = new();
        private List<Column> _hxColsHorizontal = new();
        private List<Column> _hxColsTaskbar = new();
        private HorizontalLayout? _hxLayout;
        private readonly Dictionary<string, long> _overheatStartTimes = new();
        private long _nextAlert;
        public MainForm MainForm => _form;
        
        // 辅助判断当前渲染状态是否为横屏 (用于 AppActions 判断是否切换了模式)
        // 只有在 Render 并在横屏分支运行后 _hxLayout 才不为 null
        // 竖屏模式下 ApplyTheme 会将其重置为 null
        public bool IsLayoutHorizontal => _hxLayout != null;

        public List<Column> GetTaskbarColumns() => _hxColsTaskbar;
        private List<GroupLayoutInfo> _taskbarDetails = [];
        internal List<GroupLayoutInfo> GetTaskbarDetails() => _taskbarDetails;

        public UIController(Settings cfg, MainForm form)
        {
            _cfg = cfg;
            _form = form;
            _appearance = new AdaptiveAppearance(form, cfg);
            _mon = new HardwareMonitor(cfg);

            _layout = new UILayout(ThemeManager.Current);

            _timer = new System.Windows.Forms.Timer { Interval = Math.Max(80, _cfg.RefreshMs) };
            _timer.Tick += (_, __) => Tick();
            _timer.Start();

            ApplyTheme(_cfg.Skin);
            if (_form.IsHandleCreated) _form.BeginInvoke(Tick);
            else _form.Shown += (_, _) => Tick();
        }

        public void ApplyTheme(string name, bool retainData = false)
        {
            // 1. 先保留旧主题的引用 (为了稍后释放)
            var oldTheme = ThemeManager.Current;

            // 2. 清理全局画刷缓存 (这不会影响 ThemeManager 的字体了，因为解耦了)
            ThemeManager.ClearCaches();

            // 3. 加载新主题 (Current 指向新对象，包含全新的字体)
            // 如果主题名相同且要求保留数据，可以考虑跳过 Load，但为了应用 Scale 还是重新 Load 比较稳妥
            // 或者优化：ThemeManager.Load 内部判断是否已加载
            ThemeManager.Load(name, _cfg.SmartStyle);
            var t = ThemeManager.Current;

            // 4. 安全释放旧主题的字体
            // 此时 Current 已经是新主题了，Paint 事件只会用新字体，所以释放旧的是安全的
            if (oldTheme != null && oldTheme != t)
            {
                oldTheme.DisposeFonts();
            }

            // ... 后续缩放逻辑保持不变 ...
            float dpiScale = _form.DeviceDpi / 96f;
            _sizing = CurrentSizing();
            float finalScale = dpiScale * _sizing.Scale;
            t.Scale(dpiScale, _sizing.Scale, _sizing.Text);
            t.Layout.Width = (int)(_cfg.PanelWidth * finalScale);

            _layout = new UILayout(t);
            _hxLayout = null;

            if (!retainData)
            {
                BuildMetrics();
                BuildHorizontalColumns();
            }
            else
            {
                // [Safety Check] Even if retaining data, ensure we have content.
                // This handles cases where we switch modes but data wasn't built for that mode yet.
                if (_groups.Count == 0) BuildMetrics();
                if (_cfg.HorizontalMode && _hxColsHorizontal.Count == 0) BuildHorizontalColumns();
            }
            
            _layoutDirty = true;

            _form.BackColor = ThemeManager.ParseColor(t.Color.Background);
            _appearance.Reset();

            _timer.Interval = Math.Max(80, _cfg.RefreshMs);
            Arrange();
            _form.Invalidate();
        }

        public void RebuildLayout()
        {
            BuildMetrics();
            BuildHorizontalColumns(); 
            _layoutDirty = true;
            Arrange();
            _form.Invalidate();
        }

        public void SetDragging(bool dragging)
        {
            _dragging = dragging;
            if (dragging) _appearance.Pause();
        }

        internal ColorConfig? AutomaticColors => _cfg.SmartStyle ? DisplayTheme.Color : null;
        internal Theme DisplayTheme => _appearance.Resolve(ThemeManager.Current);

        private void Arrange()
        {
            if (!_layoutDirty || _disposed) return;
            _layoutDirty = false;
            var theme = DisplayTheme;
            Size size;
            int available = Screen.FromControl(_form).WorkingArea.Width;
            if (_cfg.CanvasActive)
            {
                float scale = theme.Layout.LayoutScale;
                size = Size.Round(new SizeF(_cfg.Canvas.Width * scale, _cfg.Canvas.Height * scale));
            }
            else if (_cfg.HorizontalMode)
            {
                _hxLayout ??= new HorizontalLayout(theme, _form.Width, LayoutMode.Horizontal, _cfg, _form);
                int height = _hxLayout.Build(_hxColsHorizontal, availableWidth: available);
                size = new Size(_hxLayout.PanelWidth, height);
            }
            else
            {
                int height = _layout.Build(_groups, _cfg.BarHeight, _cfg.VerticalColumns, available);
                size = new Size(_layout.PanelWidth, height);
            }
            if (_form.ClientSize != size) _form.ClientSize = size;
        }

        public void Render(Graphics g)
        {
            var theme = DisplayTheme;
            if (_cfg.CanvasActive)
                CanvasRenderer.Draw(g, _cfg.Canvas, theme, theme.Layout.LayoutScale, _canvasValues, automatic: _cfg.SmartStyle);
            else if (_cfg.HorizontalMode)
                HorizontalRenderer.Render(g, theme, _hxColsHorizontal, _form.ClientSize.Width);
            else UIRenderer.Render(g, _groups, theme);
        }

        private bool _busy;
        private bool _disposed;

        private async void Tick()
        {
            if (_disposed || _busy || (_dragging && !_cfg.LogEnabled)) return;
            _busy = true;

            try
            {
                // 计数器读取和硬件访问全部留在采样线程，界面只接收完整的一帧。
                var keys = _keys;
                await Task.Run(() => Sample(keys));
                if (_disposed || _form.IsDisposed || _form.Disposing || keys != _keys) return;
                (_readings, _pending) = (_pending, _readings);
                if (TraceSessions.TakeNotice() is string notice)
                    _form.ShowNotification("SlimMonitor", LanguageManager.T("Editor." + notice), ToolTipIcon.Warning);
                bool calibrated = _calibration.Update(_cfg, _mon.FreshReadings, Environment.TickCount64);
                if (_cfg.AutoDeviceChanged)
                {
                    _cfg.AutoDeviceChanged = false;
                    _cfg.Save(background: true);
                }
                _cfg.SaveMaxRecordsIfDue();
                if (_dashboard) InfoService.Instance.Update();
                var power = _battery ? MetricUtils.GetPowerStatus() : default;
                var capacity = (_cfg.DetectedRamTotalGB, _cfg.DetectedGpuVramTotalGB);
                bool unitsChanged = power != _power || capacity != _capacity;
                _power = power;
                _capacity = capacity;

                bool UpdateItem(MetricItem? item)
                {
                    if (item == null) return false;
                    if (item.DashboardKey is string key)
                    {
                        var text = InfoService.Instance.GetValue(key);
                        if (text == item.TextValue) return false;
                        item.TextValue = text;
                        return true;
                    }
                    if (calibrated) item.InvalidateFormat();
                    var value = ReadOnce(item.Key);
                    bool changed = item.Value != (float?)value;
                    item.Value = (float?)value;
                    float previous = item.DisplayValue;
                    item.TickSmooth(_cfg.AnimationSpeed);
                    return calibrated || changed || item.DisplayValue != previous;
                }

                bool UpdateColumns(List<Column> columns)
                {
                    bool changed = false;
                    foreach (var col in columns)
                    {
                        changed |= UpdateItem(col.Top);
                        changed |= UpdateItem(col.Bottom);
                    }
                    return changed;
                }

                bool panelChanged = false;
                foreach (var group in _groups)
                    foreach (var item in group.Items) panelChanged |= UpdateItem(item);
                _paintPending |= panelChanged || unitsChanged;
                if (_cfg.ShowTaskbar)
                {
                    bool changed = UpdateColumns(_hxColsTaskbar);
                    TaskbarUpdated?.Invoke(changed || unitsChanged);
                }

                if (_cfg.LogEnabled) Log.Record(_cfg, ReadOnce, DateTimeOffset.Now);
                CheckTemperatureAlert();

                // 驱动 DashboardService 更新
                if (_cfg.HorizontalMode && _hxLayout?.NeedsLayout() == true) _layoutDirty = true;
                if ((_paintPending || _layoutDirty) && _form.Visible && !_dragging &&
                    _form.WindowState != FormWindowState.Minimized && _form is not MainForm { DockedAway: true })
                {
                    Arrange();
                    _paintPending = false;
                    _form.Invalidate();
                }
            }
            catch (Exception ex) { DiagnosticsLog.Write("Sampling", ex); }
            finally
            {
                _busy = false;
            }
        }

        private void BuildMetrics()
        {
            _groups = _cfg.MonitorItems.Where(_cfg.OnPanel)
                .OrderBy(item => item.SortIndex)
                .GroupBy(item => item.UIGroup)
                .Select(group => new GroupLayoutInfo(group.Key, group.Select(CreateMetric).ToList())
                {
                    HideTitle = _cfg.HiddenGroupTitles.Contains(group.Key),
                    Label = _cfg.GroupAliases.GetValueOrDefault(group.Key, LanguageManager.GetOriginal("Groups." + group.Key))
                }).ToList();
            _canvasValues.Clear();
            if (_cfg.CanvasActive)
                foreach (var group in _groups)
                    foreach (var item in group.Items) _canvasValues[item.Key] = item;
        }

        private void BuildHorizontalColumns()
        {
            // 横向浮窗只重排现有面板项，不再创建一份带任务栏简称的副本。
            _hxColsHorizontal = _cfg.HorizontalMode
                ? PackColumns(_groups.SelectMany(group => group.Items), _cfg.HorizontalSingleLine) : [];

            var taskbar = _cfg.ShowTaskbar
                ? _cfg.MonitorItems.Where(m => m.VisibleInTaskbar).OrderBy(m => m.TaskbarSortIndex).Select(CreateMetric).ToList()
                : [];
            _hxColsTaskbar = PackColumns(taskbar, _cfg.TaskbarSingleLine);
            _taskbarDetails = [];
            if (_cfg.TaskbarHoverShowAll)
            {
                foreach (var item in taskbar)
                {
                    string group = item.BoundConfig?.UIGroup ?? "";
                    if (_taskbarDetails.Count == 0 || _taskbarDetails[^1].GroupName != group)
                        _taskbarDetails.Add(new GroupLayoutInfo(group, []));
                    _taskbarDetails[^1].Items.Add(item);
                }
            }

            var keys = new HashSet<string>();
            _dashboard = _battery = false;
            foreach (var item in _cfg.MonitorItems)
            {
                if (!_cfg.OnPanel(item) && !(_cfg.ShowTaskbar && item.VisibleInTaskbar)) continue;
                if (item.Key.StartsWith("DASH.", StringComparison.Ordinal)) _dashboard = true;
                else keys.Add(item.Key);
                _battery |= item.Key.StartsWith("BAT.", StringComparison.Ordinal);
            }
            if (_cfg.AlertTempEnabled) keys.UnionWith(["CPU.Temp", "GPU.Temp", "DISK.Temp", "MOBO.Temp"]);
            _calibration.Reset();
            Log.ResetColumns();
            _keys = keys.ToArray();
        }

        internal static List<Column> PackColumns(IEnumerable<MetricItem> items, bool singleLine)
        {
            var columns = new List<Column>();
            foreach (var item in items)
            {
                if (!singleLine && columns.Count > 0 && columns[^1].Bottom == null) columns[^1].Bottom = item;
                else columns.Add(new Column { Top = item });
            }
            return columns;
        }

        private MetricItem CreateMetric(MonitorItemConfig cfg)
        {
            var item = new MetricItem(_cfg)
            {
                Key = cfg.Key, BoundConfig = cfg, Label = cfg.DefaultLabel, ShortLabel = cfg.DefaultShort
            };

            if (item.DashboardKey is string dashboard)
                item.TextValue = InfoService.Instance.GetValue(dashboard);
            else
            {
                item.Value = (float?)ReadOnce(item.Key);
                item.DisplayValue = item.Value ?? 0;
            }
            return item;
        }

        private void CheckTemperatureAlert()
        {
            if (!_cfg.AlertTempEnabled) 
            {
                _overheatStartTimes.Clear();
                return;
            }

            long now = Environment.TickCount64;
            if (now < _nextAlert) return;

            int globalThreshold = _cfg.AlertTempThreshold; 
            int diskThreshold = Math.Clamp(globalThreshold - 20, 1, 60);

            List<string>? alertLines = null;
            bool diskOnly = true;

            void Check(string key, int threshold)
            {
                if (ReadOnce(key) is double val && val >= threshold)
                {
                    if (!_overheatStartTimes.ContainsKey(key))
                        _overheatStartTimes[key] = now;
                    
                    if (now - _overheatStartTimes[key] >= 5000)
                    {
                        var label = LanguageManager.T("Short." + key);
                        diskOnly &= key == "DISK.Temp";
                        var suffix = key == "DISK.Temp" ? $" (≥{threshold}°C)" : "";
                        (alertLines ??= new()).Add($"{label} {LanguageManager.T("Menu.AlertTemp")}: {val:F0}°C{suffix}");
                    }
                }
                else
                {
                    if (_overheatStartTimes.ContainsKey(key))
                        _overheatStartTimes.Remove(key);
                }
            }

            Check("CPU.Temp", globalThreshold);
            Check("GPU.Temp", globalThreshold);
            Check("MOBO.Temp", globalThreshold);
            Check("DISK.Temp", diskThreshold);

            if (alertLines != null)
            {
                string alertTitle = LanguageManager.T("Menu.AlertTemp");
                string thresholdText = (diskOnly)
                    ? $"(≥{diskThreshold}°C)"
                    : $"(≥{globalThreshold}°C)";

                alertTitle += $" {thresholdText}";
                string bodyText = string.Join("\n", alertLines);
                
                (_form).ShowNotification(alertTitle, bodyText, ToolTipIcon.Warning);
                _nextAlert = now + 180000;
            }
        }
        public void Dispose()
        {
            _disposed = true;
            _timer.Stop();
            _timer.Dispose();
            _appearance.Dispose();
            Log.Clear();
            _mon.Dispose();
        }
    }
}
