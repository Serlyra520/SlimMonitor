using System;
using System.Drawing;
using System.Linq; // 需要 Linq 来查询 Config
using SlimMonitor.src.Core;

namespace SlimMonitor
{
    public enum MetricRenderStyle
    {
        StandardBar, 
        TwoColumn,   
        TextOnly     
    }

    public class MetricItem
    {
        // [新增] 绑定原始配置对象，实现动态 Label
        public MonitorItemConfig BoundConfig { get; set; }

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
                string shortResolved = BoundConfig?.TaskbarLabel ?? "";
                if (!string.IsNullOrEmpty(shortResolved)) return shortResolved;

                return _shortLabel;
            }
            set => _shortLabel = UIUtils.Intern(value);
        }
        
        public float? Value { get; set; } = null;
        public float DisplayValue { get; set; } = 0f;
        public string TextValue { get; set; } = null;

        // =============================
        // 缓存字段
        // =============================
        private float _cachedDisplayValue = -99999f; 
        private (bool Ac, bool Charging) _cachedPowerState = (false, false); // [Fix] 缓存完整电源状态
        private string _formatted = "";
        private bool _taskbar;
        private string? _unitFormat;
        private float _capacity;
        internal string? DashboardKey { get; private set; }

        public int CachedColorState { get; private set; } = 0;
        public double CachedPercent { get; private set; } = 0.0;

        internal void InvalidateFormat() => _formatted = "";

        public Color GetTextColor(Theme t)
        {
            return UIUtils.GetStateColor(CachedColorState, t, true);
        }

        // 纵向和横向浮窗使用同一套名称与单位，紧凑格式仅用于任务栏。
        public string GetFormattedText(bool taskbar)
        {
            if (TextValue == null && (Key is "CPU.Temp" or "FPS") &&
                (!Value.HasValue || !float.IsFinite(Value.Value) || Key == "CPU.Temp" && Value <= 0))
            {
                CachedPercent = 0;
                CachedColorState = MetricUtils.STATE_SAFE;
                _formatted = "";
                return "—";
            }

            var cfg = BoundConfig;
            if (cfg == null)
            {
                 // Fallback: This should rarely happen if initialized correctly
                 cfg = Settings.Load().MonitorItems.FirstOrDefault(x => x.Key == Key);
            }
            
            string? userFormat = taskbar ? cfg?.UnitTaskbar : cfg?.UnitPanel;

            if (cfg?.Source is { } source)
            {
                CachedColorState = MetricUtils.STATE_SAFE;
                CachedPercent = 0;
                if (!Value.HasValue || !float.IsFinite(Value.Value)) return "—";
                float raw = Value.Value;
                if (source.Unit == "%") CachedPercent = Math.Clamp(raw / 100d, 0, 1);
                if (source.Kind == "Temperature") CachedPercent = Math.Clamp(raw / 100d, 0, 1);
                if (source.Kind is "Temperature" or "Load" or "ProcessCpu" or "ProcessGpu" or "Used" or "CommitLoad")
                    CachedColorState = MetricUtils.GetState(source.Kind == "Temperature" ? "CPU.Temp" : "CPU.Load", raw);
                if (source.Kind == "Health") CachedColorState = raw switch { 1 => 1, 2 => 2, _ => 0 };
                return source.Format(raw, userFormat);
            }

           if (TextValue != null) 
            {
                // [Optimization] 统一使用 MetricUtils 处理单位逻辑
                var ctx = taskbar ? MetricUtils.UnitContext.Taskbar : MetricUtils.UnitContext.Panel;
                string defUnit = MetricUtils.GetUnitStr(Key, null, ctx);

                // 2. 确定最终单位 (自动处理：用户设为Null时用默认，否则用自定义)
                string finalUnit = MetricUtils.GetDisplayUnit(Key, defUnit, userFormat);

                // 3. 智能拼接：如果文本里还没包含这个单位，就拼上去
                if (!string.IsNullOrEmpty(finalUnit) && !TextValue.EndsWith(finalUnit))
                {
                    return TextValue + finalUnit;
                }

                return TextValue;
            }

            // 4. Numeric Value Processing (Hardware items)
            // [Fix] 增加充电状态检查：如果数值变了 OR (是电池相关项 AND 电源状态变了) -> 强制刷新
            var power = Key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase) ? MetricUtils.GetPowerStatus() : default;
            float capacity = Key switch
            {
                "MEM.Load" => Settings.DetectedRamTotalGB,
                "GPU.VRAM" => Settings.DetectedGpuVramTotalGB,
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
                string number = MetricUtils.GetValueStr(Key, DisplayValue, taskbar && string.IsNullOrEmpty(userFormat), userFormat);
                string unit = MetricUtils.GetUnitStr(Key, DisplayValue, context);
                _formatted = number + MetricUtils.GetDisplayUnit(Key, unit, userFormat);
                CachedColorState = MetricUtils.GetState(Key, DisplayValue);
                CachedPercent = MetricUtils.GetProgressValue(Key, DisplayValue);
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
            if (diff < 0.05f) 
            {
                DisplayValue = target;
                return;
            }

            // 大幅跳变或高速模式直接更新
            if (diff > 15f || speed >= 0.9) DisplayValue = target;
            else DisplayValue += (float)((target - DisplayValue) * speed);
        }
    }
}
