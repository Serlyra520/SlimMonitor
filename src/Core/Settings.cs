using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.Text.Json.Serialization;
using SlimMonitor.Core;
namespace SlimMonitor
{
    public class Settings : IJsonOnDeserialized
    {
        // ====== 基础设置 ======
        public string Skin { get; set; } = ThemeManager.DefaultName;
        public bool TopMost { get; set; } = true;
        public bool AutoStart { get; set; } = false;
        public bool CheckUpdates { get; set; } = true;
        public DateTime LastUpdateCheckUtc { get; set; }
        public string LatestRelease { get; set; } = "";
        public int RefreshMs { get; set; } = 1000;
        public double AnimationSpeed { get; set; } = 0.35;
        public Point Position { get; set; } = new Point(-1, -1);

        // ====== 界面与行为 ======
        public bool ScanPowerDevices { get; set; }
        public bool ScanControllers { get; set; }
        public bool UseCanvas { get; set; }
        [JsonPropertyName("Canvas")] public CanvasLayout DefaultCanvas { get; set; } = new();
        public Dictionary<string, CanvasLayout> CanvasPresets { get; set; } = new();
        public string ActivePreset { get; set; } = "";
        [JsonIgnore] public CanvasLayout Canvas => CanvasPresets.GetValueOrDefault(ActivePreset) ?? DefaultCanvas;
        [JsonIgnore] public bool CanvasActive => UseCanvas;
        public bool AutoHorizontal { get; set; }
        public int VerticalColumns { get; set; } = 1;
        public int HorizontalBarHeight { get; set; }
        public HashSet<string> HiddenGroupTitles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public int HorizontalColumns { get; set; }
        [JsonIgnore] public bool HorizontalMode => !UseCanvas && AutoHorizontal;

        // 旧版横条优先于自由画布，即使两个标志同时为真也要恢复原来的显示方式。
        private bool _legacyHorizontal;
        [JsonPropertyName("HorizontalMode")]
        public bool LegacyHorizontal { set => _legacyHorizontal = value; }
        void IJsonOnDeserialized.OnDeserialized()
        {
            if (_legacyHorizontal) { UseCanvas = false; AutoHorizontal = true; }
            CanvasPresets ??= new();
            if (ActivePreset == null || !CanvasPresets.ContainsKey(ActivePreset)) ActivePreset = "";
            Normalize();
        }

        internal void Normalize()
        {
            RefreshMs = Math.Clamp(RefreshMs, 100, 60000);
            Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, .1, 1) : .95;
            UIScale = double.IsFinite(UIScale) ? Math.Clamp(UIScale, .5, 2) : 1;
            AnimationSpeed = Math.Clamp(AnimationSpeed, .01, 1);
            LogSizeMB = Math.Clamp(LogSizeMB, 1, 4096);
            TrafficRetentionDays = Math.Clamp(TrafficRetentionDays, 0, 36500);
            LogMinutes = Math.Clamp(LogMinutes, 1, 43200);
            LogIntervalSeconds = Math.Clamp(LogIntervalSeconds, 1, 3600);
            OverlayRecoverySeconds = Math.Clamp(OverlayRecoverySeconds, 0, 60);
            BarHeight = Math.Clamp(BarHeight, 0, 16);
            HorizontalBarHeight = Math.Clamp(HorizontalBarHeight, 0, 16);
            HiddenGroupTitles ??= new(StringComparer.OrdinalIgnoreCase);
            PanelWidth = Math.Clamp(PanelWidth, 120, 1600);
            AlertTempThreshold = Math.Clamp(AlertTempThreshold, 30, 125);
            TaskbarFontSize = float.IsFinite(TaskbarFontSize) ? Math.Clamp(TaskbarFontSize, 6, 40) : DEFAULT_TB_SIZE_BOLD;
            TaskbarItemSpacing = Math.Clamp(TaskbarItemSpacing, 0, 128);
            TaskbarInnerSpacing = Math.Clamp(TaskbarInnerSpacing, 0, 128);
            TaskbarVerticalPadding = Math.Clamp(TaskbarVerticalPadding, 0, 32);
            HorizontalItemSpacing = Math.Clamp(HorizontalItemSpacing, 0, 128);
            HorizontalInnerSpacing = Math.Clamp(HorizontalInnerSpacing, 0, 128);
            TaskbarManualOffset = Math.Clamp(TaskbarManualOffset, -8192, 8192);
            Thresholds ??= new();
            Thresholds.Normalize();
            CanvasPresets ??= new();
            TaskbarMonitorDevice ??= "";
            PreferredNetwork ??= "";
            PreferredDisk ??= "";
            PreferredGpu ??= "";
            PreferredBattery ??= "";
            PreferredCpuFan ??= "";
            PreferredCaseFan ??= "";
            PreferredCpuPump ??= "";
            PreferredMoboTemp ??= "";
            HardwareCalibration.Normalize(this);
            static string ColorOr(string? value, string fallback) =>
                value is { Length: 7 } && value.StartsWith('#') && value.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0 ? value : fallback;
            TaskbarColorBg = ColorOr(TaskbarColorBg, "#D2D2D2");
            TaskbarColorLabel = ColorOr(TaskbarColorLabel, "#141414");
            TaskbarColorSafe = ColorOr(TaskbarColorSafe, "#008040");
            TaskbarColorWarn = ColorOr(TaskbarColorWarn, "#B57500");
            TaskbarColorCrit = ColorOr(TaskbarColorCrit, "#C03030");
            VerticalColumns = Math.Clamp(VerticalColumns, 1, 4);
            HorizontalColumns = Math.Clamp(HorizontalColumns, 0, 12);
        }

        public bool OnPanel(MonitorItemConfig item)
        {
            if (!CanvasActive) return item.VisibleInPanel;
            foreach (var metric in Canvas.Items)
                if (metric.Key == item.Key) return true;
            return false;
        }

        public double Opacity { get; set; } = 0.95;
        public string Language { get; set; } = "";
        public bool ClickThrough { get; set; } = false;
        public bool AutoHide { get; set; }
        public bool SnapToEdges { get; set; } = true;
        private bool? _smartStyle;
        public bool SmartStyle { get => _smartStyle ?? true; set => _smartStyle = value; }

        // 升级时沿用原有配色开关。只读入旧键，保存时仅输出 SmartStyle。
        [JsonPropertyName("SmartContrast")]
        public bool LegacySmartContrast { set => _smartStyle ??= value; }
        public bool LogEnabled { get; set; }
        public Keys OverlayHotkey { get; set; } = Keys.Control | Keys.F1;
        public int LogSizeMB { get; set; } = 10;
        public int TrafficRetentionDays { get; set; }
        public int LogMinutes { get; set; } = 60;
        public int LogIntervalSeconds { get; set; } = 1;
        public int OverlayRecoverySeconds { get; set; } = 2;
        public bool ClampToScreen { get; set; } = true;
        public int BarHeight { get; set; } = 4;
        public int PanelWidth { get; set; } = 240;
        public double UIScale { get; set; } = 1.0;

        // ====== 硬件相关 ======
        public string PreferredNetwork { get; set; } = "";
        public string LastAutoNetwork { get; set; } = "";
        public string PreferredDisk { get; set; } = "";
        public string LastAutoDisk { get; set; } = "";
        public string PreferredGpu { get; set; } = "";
        public string PreferredBattery { get; set; } = "";
        
        // ★★★ [新增] 首选风扇 ★★★
        public string PreferredCpuFan { get; set; } = "";
        public string PreferredCpuPump { get; set; } = ""; // 保存用户选的水冷接口
        public string PreferredCaseFan { get; set; } = "";
        public string PreferredMoboTemp { get; set; } = "";
        
        // 主窗体所在的屏幕设备名 (用于记忆上次位置)
        public string ScreenDevice { get; set; } = "";

        // ====== 任务栏 ======
        public bool ShowTaskbar { get; set; } = false;
        public bool HideMainForm { get; set; } = false;
        public bool HideTrayIcon { get; set; } = false;
        public bool TaskbarAlignLeft { get; set; } = true;
        
        // ★★★ 任务栏：预设模式选择 (1=Bold/Big, 0=Regular/Small) ★★★
        // Default = -1 用于检测老用户迁移
        public int TaskbarPresetStyle { get; set; } = -1;

        // ★★★ 任务栏：自定义布局参数 ★★★
        // 开启后，将忽略预设的"粗体/细体"逻辑，强制使用以下参数
        public bool TaskbarCustomLayout { get; set; } = false; 

        public string TaskbarFontFamily { get; set; } = DEFAULT_TB_FONT;
        public float TaskbarFontSize { get; set; } = DEFAULT_TB_SIZE_BOLD;
        public bool TaskbarFontBold { get; set; } = true;
        
        // 间距配置 (单位: px, 会自动随 DPI 缩放)
        public int TaskbarItemSpacing { get; set; } = DEFAULT_TB_GAP;      // 组与组之间的间距
        public int TaskbarInnerSpacing { get; set; } = DEFAULT_TB_INNER_BOLD;     // 标签与数值之间的间距
        public int TaskbarVerticalPadding { get; set; } = DEFAULT_TB_VOFF;  // 垂直方向的微调/行间距
        
        // ★★★ [新增] 横条/桌面模式 间距配置 ★★★
        public int HorizontalItemSpacing { get; set; } = 12;  // 组间距 (默认 12)
        public int HorizontalInnerSpacing { get; set; } = 8;  // 标签与值间距 (默认 8)
        public bool HorizontalSingleLine { get; set; } = true; // [新增] 横条模式单行显示

        // ★★★ 常量定义：用于 GetStyle 中的默认策略 ★★★
        public const string DEFAULT_TB_FONT = "Microsoft YaHei UI"; // 任务栏默认字体（兼容多语言环境，系统自带）
        public const float DEFAULT_TB_SIZE_BOLD = 10f; // 粗字模式默认字号（提升可读性）
        public const float DEFAULT_TB_SIZE_REGULAR = 9f; // 细字模式默认字号（节省空间，更精致）
        public const int DEFAULT_TB_GAP = 6; // 任务栏组间距默认值（不同监控项之间的距离）
        public const int DEFAULT_TB_INNER_BOLD = 8; // 粗字模式标签与值间距默认值（更宽的间距适配粗体）
        public const int DEFAULT_TB_INNER_REGULAR = 6; // 细字模式标签与值间距默认值（紧凑布局）
        public const int DEFAULT_TB_VOFF = 2; // 任务栏垂直内边距默认值（用于垂直居中微调）

        
        // ★★★ 新增：指定任务栏显示的屏幕设备名 ("" = 自动/主屏) ★★★
        public string TaskbarMonitorDevice { get; set; } = "";

        // 任务栏行为配置
        public bool TaskbarClickThrough { get; set; } = false;     // 鼠标穿透
        public bool TaskbarSingleLine { get; set; } = false;// 单行显示
        public bool TaskbarHoverShowAll { get; set; } = false; // [新增] 悬浮显示所有监控项
        public int TaskbarManualOffset { get; set; } = 0;// 手动偏移量 (像素)

        // ====== 任务栏：高级自定义外观 ======
        public bool TaskbarCustomStyle { get; set; } = false; // 总开关
        public string TaskbarColorLabel { get; set; } = "#141414"; // 标签颜色
        public string TaskbarColorSafe { get; set; } = "#008040";  // 正常 (淡绿)
        public string TaskbarColorWarn { get; set; } = "#B57500";  // 警告 (金黄)
        public string TaskbarColorCrit { get; set; } = "#C03030";  // 严重 (橙红)
        public string TaskbarColorBg { get; set; } = "#D2D2D2";    // 防杂边背景色 (透明键)

        // 双击动作配置
        public int MainFormDoubleClickAction { get; set; } = 0;
        public int TaskbarDoubleClickAction { get; set; } = 0;

        // 内存/显存显示模式
        public int MemoryDisplayMode { get; set; } = 1;

        // ★ 2. 运行时缓存：存储探测到的总容量 (GB)
        [JsonIgnore] public float DetectedRamTotalGB { get; set; } = 0;
        [JsonIgnore] public float DetectedGpuVramTotalGB { get; set; } = 0;

        // 开启后：CPU使用率、CPU频率、内存占用、磁盘读写 将优先从 Windows 计数器读取
        public bool UseWinPerCounters { get; set; } = true;

        // ★★★ [新增] 忽略 SMB (局域网文件传输) 流量 ★★★
        public bool IgnoreSmbTraffic { get; set; } = true;
        
        // ====== 记录与报警 ======
        public Dictionary<string, float> ManualLimits { get; set; } = new();
        public float RecordedMaxCpuPower { get; set; } = 65.0f;
        public float RecordedMaxCpuClock { get; set; } = 4200.0f;
        public float RecordedMaxGpuPower { get; set; } = 100.0f;
        public float RecordedMaxGpuClock { get; set; } = 1800.0f;
        
        // ★★★ [新增] FPS 固定最大值 (用于进度条上限，推荐 144) ★★★
        public float RecordedMaxFps { get; set; } = 144.0f;

        // ★★★ [新增] 风扇最大值记录 ★★★
        public float RecordedMaxCpuFan { get; set; } = 4000;
        public float RecordedMaxCpuPump { get; set; } = 5000; // 水冷最大转速 (用于百分比计算)
        public float RecordedMaxGpuFan { get; set; } = 3500;
        public float RecordedMaxChassisFan { get; set; } = 3000;

        public bool MaxLimitTipShown { get; set; } = false;
        
        public bool AlertTempEnabled { get; set; } = false;
        public int AlertTempThreshold { get; set; } = 80;

        public ThresholdsSet Thresholds { get; set; } = new ThresholdsSet();


        [JsonIgnore] public long SessionUploadBytes { get; set; } = 0;
        [JsonIgnore] public long SessionDownloadBytes { get; set; } = 0;
        internal bool MaxRecordsChanged;
        internal volatile bool AutoDeviceChanged;
        internal long LastAutoSaveTick = -30000;

        public Dictionary<string, string> GroupAliases { get; set; } = new Dictionary<string, string>();
        public List<MonitorItemConfig> MonitorItems { get; set; } = new List<MonitorItemConfig>();

        // ★★★ [新增] 极简样式封装（复制到 Settings 类里） ★★★
        public readonly record struct TBStyle(string Font, float Size, bool Bold, int Gap, int Inner, int VOff);

        // ★★★ 核心修复：添加全局保存锁，防止重置时被自动保存覆盖 ★★★
        [JsonIgnore]
        public static bool GlobalBlockSave 
        { 
            get => SettingsHelper.GlobalBlockSave; 
            set => SettingsHelper.GlobalBlockSave = value; 
        }

        // ★★★ 优化 2：全局单例引用 ★★★
        private static Settings? _instance;

        // ★★★ 优化 3：改造 Load 方法为单例模式 ★★★
        private static readonly object LoadGate = new();
        public static Settings Load(bool forceReload = false)
        {
            lock (LoadGate)
            {
                if (_instance == null || forceReload) _instance = SettingsHelper.Load(forceReload);
                return _instance;
            }
        }

        // Helper method to get taskbar style moved to SettingsHelper

        public Settings DeepClone()
        {
            var copy = (Settings)MemberwiseClone();
            copy.MonitorItems = MonitorItems.Select(item => item.Copy()).ToList();
            copy.CanvasPresets = CanvasPresets.ToDictionary(entry => entry.Key, entry => entry.Value.Copy());
            copy.DefaultCanvas = DefaultCanvas.Copy();
            copy.GroupAliases = new(GroupAliases);
            copy.HiddenGroupTitles = new(HiddenGroupTitles, StringComparer.OrdinalIgnoreCase);
            copy.ManualLimits = new(ManualLimits);
            copy.Thresholds = Thresholds.Copy();
            return copy;
        }
    }

    public class MonitorItemConfig : IJsonOnDeserialized
    {
        // ★★★ 核心优化：使用字符串驻留池解决内存浪费 ★★★
        private string _key = "";
        internal MonitorItemConfig Copy() => (MonitorItemConfig)MemberwiseClone();

        // 极简缓存：复用首个实例作为原型 (0 GC)
        private static readonly ConcurrentDictionary<string, (string CachedItemsKey, string CachedUIGroup, string CachedGroupsKey)> _protoCache = new();

        // [Optimization] Cache keys to avoid string concatenation in hot paths
        [JsonIgnore] public string CachedUIGroup { get; private set; } = "";
        [JsonIgnore] public string CachedItemsKey { get; private set; } = ""; // Items.Key
        [JsonIgnore] public string CachedGroupsKey { get; private set; } = ""; // Groups.UIGroup

        public string Key 
        { 
            get => _key; 
            set 
            {
                string k = UIUtils.Intern(value ?? "");
                if (_key == k) return;
                _key = k;

                // 极简模式：直接从缓存的原型对象拷贝所有属性，无需额外对象分配
                if (_protoCache.TryGetValue(k, out var p))
                {
                    CachedItemsKey = p.CachedItemsKey;
                    CachedUIGroup = p.CachedUIGroup;
                    CachedGroupsKey = p.CachedGroupsKey;
                    return;
                }

                // 首次计算
                CachedItemsKey = UIUtils.Intern("Items." + _key);

                if (_key == "MEM.Load" || _key == "MOBO.Temp" || _key == "DISK.Temp" || _key == "CASE.Fan"|| _key == "FPS") 
                    CachedUIGroup = "HOST"; 
                else
                    CachedUIGroup = UIUtils.Intern(_key.Split('.')[0]); 
                
                CachedGroupsKey = UIUtils.Intern("Groups." + CachedUIGroup);
                
                // 存入缓存
                if (!k.StartsWith("EXT.", StringComparison.Ordinal)) _protoCache[k] = (CachedItemsKey, CachedUIGroup, CachedGroupsKey);
            }
        }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtraMetric? Source { get; set; }
        [JsonIgnore] public string DefaultLabel => Source?.Label ?? LanguageManager.GetOriginal(CachedItemsKey);
        [JsonIgnore] public string DefaultShort => Source?.ShortLabel ?? LanguageManager.GetOriginal("Short." + Key);
        [JsonIgnore] public bool IsExtension => Source != null && Source.Key == Key;

        public string UserLabel { get; set; } = ""; 
        public string TaskbarLabel { get; set; } = "";

        public bool HidePanelLabel { get; set; }
        public bool HidePanelUnit { get; set; }
        public bool HideTaskbarLabel { get; set; }
        public bool HideTaskbarUnit { get; set; }

        // v0.2 早期配置用空白名称和空字符串单位表示隐藏。仅在读取旧文件时迁移。
        void IJsonOnDeserialized.OnDeserialized()
        {
            if (UserLabel is { Length: > 0 } && string.IsNullOrWhiteSpace(UserLabel)) { HidePanelLabel = true; UserLabel = ""; }
            if (TaskbarLabel is { Length: > 0 } && string.IsNullOrWhiteSpace(TaskbarLabel)) { HideTaskbarLabel = true; TaskbarLabel = ""; }
            if (UnitPanel != null && string.IsNullOrWhiteSpace(UnitPanel)) { HidePanelUnit = true; UnitPanel = null; }
            if (UnitTaskbar != null && string.IsNullOrWhiteSpace(UnitTaskbar)) { HideTaskbarUnit = true; UnitTaskbar = null; }
            UserLabel ??= "";
            TaskbarLabel ??= "";
        }

        public string? UnitPanel { get; set; }
        public string? UnitTaskbar { get; set; }
        public bool VisibleInPanel { get; set; } = true;
        public bool VisibleInTaskbar { get; set; } = false;
        
        public int SortIndex { get; set; } = 0;
        // ★★★ 新增：任务栏独立排序索引 ★★★
        public int TaskbarSortIndex { get; set; } = 0;
       

        // ★★★ 新增：统一的分组属性 ★★★
        // 所有界面（主界面、设置页、菜单）都统一调用这个属性来决定它属于哪个组
        // 从而避免了在 UI 代码里到处写 if else
        [JsonIgnore]
        public string UIGroup => CachedUIGroup;
    }

    public class ThresholdsSet
    {
        internal void Normalize()
        {
            Load = Valid(Load, 60, 85, 100);
            Temp = Valid(Temp, 50, 70, 150);
            Battery ??= new() { Warn = 60, Crit = 20 };
            Battery.Warn = Math.Clamp(Battery.Warn, 0, 100);
            Battery.Crit = Math.Clamp(Battery.Crit, 0, Battery.Warn);
            DiskIOMB = Valid(DiskIOMB, 2, 8);
            NetUpMB = Valid(NetUpMB, 1, 2);
            NetDownMB = Valid(NetDownMB, 2, 8);
            DataUpMB = Valid(DataUpMB, 512, 1024);
            DataDownMB = Valid(DataDownMB, 2048, 5120);

            static ValueRange Valid(ValueRange? range, double warn, double crit, double max = 1e12)
            {
                if (range == null || !double.IsFinite(range.Warn) || !double.IsFinite(range.Crit))
                    return new ValueRange { Warn = warn, Crit = crit };
                range.Warn = Math.Clamp(range.Warn, 0, max);
                range.Crit = Math.Clamp(range.Crit, range.Warn, max);
                return range;
            }
        }

        internal ThresholdsSet Copy() => new()
        {
            Load = Load.Copy(), Temp = Temp.Copy(), Battery = Battery.Copy(), DiskIOMB = DiskIOMB.Copy(), NetUpMB = NetUpMB.Copy(),
            NetDownMB = NetDownMB.Copy(), DataUpMB = DataUpMB.Copy(), DataDownMB = DataDownMB.Copy()
        };
        public ValueRange Battery { get; set; } = new() { Warn = 60, Crit = 20 };
        public ValueRange Load { get; set; } = new ValueRange { Warn = 60, Crit = 85 };
        public ValueRange Temp { get; set; } = new ValueRange { Warn = 50, Crit = 70 };
        public ValueRange DiskIOMB { get; set; } = new ValueRange { Warn = 2, Crit = 8 };
        public ValueRange NetUpMB { get; set; } = new ValueRange { Warn = 1, Crit = 2 };
        public ValueRange NetDownMB { get; set; } = new ValueRange { Warn = 2, Crit = 8 };
        public ValueRange DataUpMB { get; set; } = new ValueRange { Warn = 512, Crit = 1024 };
        public ValueRange DataDownMB { get; set; } = new ValueRange { Warn = 2048, Crit = 5120 };
    }

    public class ValueRange
    {
        internal ValueRange Copy() => (ValueRange)MemberwiseClone();
        public double Warn { get; set; } = 0;
        public double Crit { get; set; } = 0;
    }

}
