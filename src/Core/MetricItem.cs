using System;
using System.Drawing;
using System.Linq; // 需要 Linq 来查询 Config
using SlimMonitor.Core;

namespace SlimMonitor
{
    public enum MetricRenderStyle
    {
        StandardBar, 
        TwoColumn,   
        TextOnly     
    }

    public class MetricItem(Settings? settings = null)
    {
        // [新增] 绑定原始配置对象，实现动态 Label
        public MonitorItemConfig? BoundConfig { get; set; }

        private string _key = "";
        
        public string Key 
        { 
            get => _key;
            set 
            {
                _key = UIUtils.Intern(value);
                DashboardKey = _key.StartsWith("DASH.", StringComparison.Ordinal) ? _key[5..] : null;
                _formatted = "";
            } 
        }

        private string _label = "";
        public string Label 
        {
            get 
            {
                // [Refactor] 使用统一的 Label 解析器
                if (BoundConfig?.HidePanelLabel == true) return "";
                string labelResolved = BoundConfig?.UserLabel ?? "";
                if (!string.IsNullOrEmpty(labelResolved)) return labelResolved;

                return _label;
            }
            set => _label = UIUtils.Intern(value);
        }
        
        private string _shortLabel = "";
        public string ShortLabel 
        {
            get 
            {
                // [Refactor] 使用统一的 Label 解析器
                if (BoundConfig?.HideTaskbarLabel == true) return "";
                string shortResolved = BoundConfig?.TaskbarLabel ?? "";
                if (!string.IsNullOrEmpty(shortResolved)) return shortResolved;

                return string.IsNullOrWhiteSpace(_shortLabel) ? BoundConfig?.DefaultLabel ?? _label : _shortLabel;
            }
            set => _shortLabel = UIUtils.Intern(value);
        }
        
        public float? Value { get; set; } = null;
        public float DisplayValue { get; set; } = 0f;
        public string? TextValue { get; set; }

        // =============================
        // 缓存字段
        // =============================
        private float _cachedDisplayValue = -99999f; 
        private (bool Ac, bool Charging) _cachedPowerState = (false, false); // [Fix] 缓存完整电源状态
        private string _formatted = "";
        private bool _taskbar;
        private string? _unitFormat;
        private bool _unitHidden;
        private float _capacity;
        internal string? DashboardKey { get; private set; }

        internal int CachedColorState { get; private set; } = 0;
        internal double CachedPercent { get; private set; } = 0.0;

        internal void InvalidateFormat() => _formatted = "";

        internal readonly record struct Display(string Text, double Percent, int State)
        {
            internal Color TextColor(Theme theme) => UIUtils.GetStateColor(State, theme, true);
        }

        internal Display Format(bool taskbar, string? customUnit = null, bool requireValue = false, bool? hideUnit = null)
        {
            var text = GetFormattedText(taskbar, customUnit, requireValue, hideUnit);
            return new Display(text, CachedPercent, CachedColorState);
        }

        // 纵向和横向浮窗使用同一套名称与单位，紧凑格式仅用于任务栏。
        private string? _previousText;
        private float? _previousRaw;
        public string GetFormattedText(bool taskbar, string? customUnit = null, bool requireValue = false, bool? hideUnit = null)
        {
            if (TextValue == null && (requireValue || Key is "CPU.Temp" or "FPS" or "CPU.Load" or "CPU.Pump" or "CPU.Fan" or "GPU.Fan" or "CASE.Fan" or "MOBO.Temp" or "DISK.Temp" || BoundConfig?.Source != null) &&
                (!Value.HasValue || !float.IsFinite(Value.Value) || Key == "CPU.Temp" && Value <= 0))
            {
                CachedPercent = 0;
                CachedColorState = MetricUtils.STATE_SAFE;
                _formatted = "";
                _previousRaw = null;
                return "—";
            }

            var cfg = BoundConfig;
            bool hidden = hideUnit ?? (taskbar ? cfg?.HideTaskbarUnit : cfg?.HidePanelUnit) == true;
            string? userFormat = customUnit ?? (taskbar ? cfg?.UnitTaskbar : cfg?.UnitPanel);
            if (_unitHidden != hidden) { _formatted = ""; _unitHidden = hidden; }

            if (cfg?.Source is { } source)
            {
                if (_formatted.Length > 0 && _previousRaw == Value && _unitFormat == userFormat) return _formatted;
                _previousRaw = Value;
                _unitFormat = userFormat;
                CachedColorState = MetricUtils.STATE_SAFE;
                CachedPercent = 0;
                if (!Value.HasValue || !float.IsFinite(Value.Value)) return "—";
                float raw = Value.Value;
                if (source.Unit == "%") CachedPercent = Math.Clamp(raw / 100d, 0, 1);
                if (source.Kind == "Temperature") CachedPercent = Math.Clamp(raw / 100d, 0, 1);
                if (source.Kind is "Temperature" or "Load" or "ProcessCpu" or "ProcessGpu" or "Used" or "CommitLoad")
                    CachedColorState = MetricUtils.GetState(source.Kind == "Temperature" ? "CPU.Temp" : "CPU.Load", raw, settings);
                if (source.Kind == "Health") CachedColorState = raw switch { 1 => 1, 2 => 2, _ => 0 };
                return _formatted = source.Format(raw, userFormat, hidden);
            }

            if (TextValue != null)
            {
                CachedPercent = 0;
                CachedColorState = MetricUtils.STATE_SAFE;
                if (_formatted.Length != 0 && _previousText == TextValue && _unitFormat == userFormat && _taskbar == taskbar)
                    return _formatted;
                _previousText = TextValue;
                _unitFormat = userFormat;
                _taskbar = taskbar;
                var ctx = taskbar ? MetricUtils.UnitContext.Taskbar : MetricUtils.UnitContext.Panel;
                string suffix = hidden ? "" : MetricUtils.GetDisplayUnit(Key, MetricUtils.GetUnitStr(Key, null, ctx, settings: settings), userFormat);
                return _formatted = TextValue.EndsWith(suffix, StringComparison.Ordinal) ? TextValue : TextValue + suffix;
            }

            // 4. Numeric Value Processing (Hardware items)
            // [Fix] 增加充电状态检查：如果数值变了 OR (是电池相关项 AND 电源状态变了) -> 强制刷新
            var power = Key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase) ? MetricUtils.GetPowerStatus() : default;
            float capacity = Key switch
            {
                "MEM.Load" => settings?.DetectedRamTotalGB ?? 0,
                "GPU.VRAM" => settings?.DetectedGpuVramTotalGB ?? 0,
                _ => 0
            };
            // 各视图使用独立的 MetricItem，只生成当前视图实际需要的文本。
            if (_formatted.Length == 0 || _taskbar != taskbar || _unitFormat != userFormat ||
                _cachedPowerState != power || _capacity != capacity || Math.Abs(DisplayValue - _cachedDisplayValue) > .005f)
            {
                _taskbar = taskbar;
                _unitFormat = userFormat;
                _cachedPowerState = power;
                _capacity = capacity;
                _cachedDisplayValue = DisplayValue;
                var context = taskbar ? MetricUtils.UnitContext.Taskbar : MetricUtils.UnitContext.Panel;
                string number = MetricUtils.GetValueStr(Key, DisplayValue, userFormat, settings);
                string unit = MetricUtils.GetUnitStr(Key, DisplayValue, context, userFormat, settings);
                _formatted = hidden ? number : number + MetricUtils.GetDisplayUnit(Key, unit, userFormat);
                CachedColorState = MetricUtils.GetState(Key, DisplayValue, settings);
                CachedPercent = MetricUtils.GetProgressValue(Key, DisplayValue, settings);
            }
            return _formatted;
        }

        public MetricRenderStyle Style { get; set; } = MetricRenderStyle.StandardBar;
        public Rectangle Bounds { get; set; } = Rectangle.Empty;

        public Rectangle LabelRect;   
        public Rectangle ValueRect;   
        public Rectangle BarRect;     
        public Rectangle BackRect;    

        public void TickSmooth(double speed)
        {
            if (!Value.HasValue) return;
            float target = Value.Value;
            float diff = Math.Abs(target - DisplayValue);
            
            // ★★★ [Fix] 核心修复：微小差异直接吸附，而不是跳过 ★★★
            var (epsilon, jump) = MetricUtils.GetType(Key) switch
            {
                MetricType.Voltage or MetricType.Current => (.001f, .5f),
                MetricType.RPM => (1f, 400f),
                MetricType.Frequency => (1f, 500f),
                MetricType.DataSpeed or MetricType.DataSize => (1f, 0f),
                _ => (.05f, 15f)
            };
            if (diff <= epsilon || diff > jump || speed >= .9 || DisplayValue == 0) DisplayValue = target;
            else DisplayValue += (float)((target - DisplayValue) * speed);
        }
    }
}
