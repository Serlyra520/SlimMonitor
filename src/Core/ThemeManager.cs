using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SlimMonitor.src.Core
{
    /// <summary>
    /// 布局配置：仅保留当前代码实际用到的字段
    /// - width:            窗体宽度（最终由 Settings.PanelWidth 覆盖）
    /// - rowHeight:        行高（各监控项基准高度）
    /// - padding:          画布外边距
    /// - cornerRadius:     窗体圆角（MainForm 应用）
    /// - groupRadius:      组块圆角（UIRenderer 应用）
    /// - groupPadding:     组块内边距
    /// - groupSpacing:     组块之间的垂直间距
    /// - groupBottom:      组块额外底部留白
    /// - itemGap:          监控项之间的垂直间距
    /// - groupTitleOffset: 组标题与块体的垂直微调
    /// </summary>
    public class LayoutConfig
    {
        public LayoutConfig Copy() => (LayoutConfig)MemberwiseClone();
        public bool ShowTitle { get; set; } = true;
        public bool ShowGroups { get; set; } = true;
        public int Width { get; set; } = 240;//不会被实际使用，运行时由 Settings.PanelWidth 覆盖
        public float LayoutScale { get; set; } = 1.0f;//不会被实际使用，运行时由 Settings.PanelWidth 覆盖
        public int RowHeight { get; set; } = 40;
        public int Padding { get; set; } = 12;

        public int CornerRadius { get; set; } = 12;
        public int GroupRadius { get; set; } = 10;

        public int GroupPadding { get; set; } = 8;
        public int GroupSpacing { get; set; } = 30;
        public int GroupBottom { get; set; } = 0;

        public int ItemGap { get; set; } = 6;
        public int GroupTitleOffset { get; set; } = 6;

        

        public void Scale(float s)
        {
            if (s <= 0f || Math.Abs(s - 1f) < 0.01f)
                return;

            Width = (int)(Width * s);
            RowHeight = (int)(RowHeight * s);
            Padding = (int)(Padding * s);
            CornerRadius = (int)(CornerRadius * s);
            GroupRadius = (int)(GroupRadius * s);
            GroupPadding = (int)(GroupPadding * s);
            GroupSpacing = (int)(GroupSpacing * s);
            GroupBottom = (int)(GroupBottom * s);
            GroupTitleOffset = (int)(GroupTitleOffset * s);
            ItemGap = (int)(ItemGap * s);
        }


    }

    /// <summary>
    /// 字体配置：
    /// - family       : 文本主字体
    /// - valueFamily  : 数值字段单独字体（等宽可读性更好）
    /// - title/group/item/value: 四类字号
    /// - bold         : 是否加粗（四类统一按该值生效）
    /// - scale        : DPI/喜好缩放系数（0.5~3.0）
    /// </summary>
    public class FontConfig
    {
        public string Family { get; set; } = "Microsoft YaHei UI";
        public string ValueFamily { get; set; } = "Consolas";

        public double Title { get; set; } = 11.5;
        public double Group { get; set; } = 10.5;
        public double Item { get; set; } = 10.0;
        public double Value { get; set; } = 10.5;

        public bool Bold { get; set; } = true;
        public int ItemSize { get; internal set; }
    }

    /// <summary>
    /// 阈值定义（warn/crit），渲染中用于切换颜色。
    /// </summary>
    public class ThresholdSet
    {
        public double Warn { get; set; } = 70;
        public double Crit { get; set; } = 90;
    }

    /// <summary>
    /// 各类指标的阈值配置（按当前 UIRenderer 的使用保留）。
    /// </summary>
    public class ThresholdConfig
    {
        public ThresholdSet Load { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet Temp { get; set; } = new() { Warn = 50, Crit = 70 };
        public ThresholdSet Vram { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet Mem { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet NetKBps { get; set; } = new() { Warn = 2048 * 1024, Crit = 8192 * 1024 };
    }

    /// <summary>
    /// 颜色配置：只保留实际使用的颜色键
    /// - Background / GroupBackground
    /// - TextTitle / TextGroup / TextPrimary
    /// - ValueSafe / ValueWarn / ValueCrit
    /// - BarBackground / BarLow / BarMid / BarHigh
    /// </summary>
    public class ColorConfig
    {
        public string Background { get; set; } = "#202225";

        public string TextTitle { get; set; } = "#FFFFFF";
        public string TextGroup { get; set; } = "#B0B0B0";
        public string TextPrimary { get; set; } = "#EAEAEA";

        public string ValueSafe { get; set; } = "#66FF99";
        public string ValueWarn { get; set; } = "#FFD666";
        public string ValueCrit { get; set; } = "#FF6666";

        public string BarBackground { get; set; } = "#1C1C1C";
        public string BarLow { get; set; } = "#00C853";
        public string BarMid { get; set; } = "#FFAB00";
        public string BarHigh { get; set; } = "#D50000";

        public string GroupBackground { get; set; } = "#2B2D31";
    }

    /// <summary>
    /// Theme 主对象：聚合 Layout / Font / Threshold / Color。
    /// 运行期还会构建 4 类 Font 对象供渲染使用。
    /// </summary>
    public class Theme
    {
        public string Name { get; set; } = "Default";
        public int Version { get; set; } = 3;

        public LayoutConfig Layout { get; set; } = new();
        public FontConfig Font { get; set; } = new();
        public ThresholdConfig Thresholds { get; set; } = new();
        public ColorConfig Color { get; set; } = new();

        internal Theme WithColors(string name, ColorConfig colors)
        {
            var view = (Theme)MemberwiseClone();
            view.Name = name;
            view.Color = colors;
            return view;
        }

        // 运行期字体（Json 忽略）
        [JsonIgnore] public Font FontTitle = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontGroup = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontItem = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontValue = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontTaskbar = SystemFonts.CaptionFont;

        // ===== 任务栏字体(写死硬编码，用来被调用) =====
        
        /// <summary>
        /// 构建 4 类字体。bold 对四类统一生效；scale 做软限制（0.5~3.0）。
        /// </summary>
        public void BuildFonts()
        {
            try
            {
                var style = Font.Bold ? FontStyle.Bold : FontStyle.Regular;
                FontTitle = new Font(Font.Family, (float)Font.Title, style);
                FontGroup = new Font(Font.Family, (float)Font.Group, style);
                FontItem = new Font(Font.Family, (float)Font.Item, style);
                
                var valueFamily = string.IsNullOrWhiteSpace(Font.ValueFamily) ? Font.Family : Font.ValueFamily;
                FontValue = new Font(valueFamily, (float)Font.Value, style);
            }
            catch
            {
                FontTitle = FontGroup = FontItem = FontValue = SystemFonts.CaptionFont;
            }
        }
        public void Scale(float dpiScale, float userScale, float? textScale = null)
        {
            Layout.LayoutScale = dpiScale * userScale;
            Layout.Scale(Layout.LayoutScale);

            var style = Font.Bold ? FontStyle.Bold : FontStyle.Regular;
            var valueFamily = string.IsNullOrWhiteSpace(Font.ValueFamily) ? Font.Family : Font.ValueFamily;
            float f = textScale ?? (userScale <= 0 ? 1.0f : userScale);

            // ★★★ 关键：先销毁旧的缩放字体，防止句柄泄露 ★★★
            DisposeFonts(); 

            // 创建新比例的字体
            FontTitle = new Font(Font.Family, (float)Font.Title * f, style);
            FontGroup = new Font(Font.Family, (float)Font.Group * f, style);
            FontItem = new Font(Font.Family, (float)Font.Item * f, style);
            FontValue = new Font(valueFamily, (float)Font.Value * f, style);
        }
        public void DisposeFonts()
        {
            // 只有非系统字体才需要 Dispose
            if (FontTitle != null && !FontTitle.IsSystemFont) FontTitle.Dispose();
            if (FontGroup != null && !FontGroup.IsSystemFont) FontGroup.Dispose();
            if (FontItem != null && !FontItem.IsSystemFont) FontItem.Dispose();
            if (FontValue != null && !FontValue.IsSystemFont) FontValue.Dispose();
        }

    }


    /// <summary>
    /// 主题管理器：负责读取 JSON、反序列化、构建字体、暴露 Current。
    /// 注意：不在此处做清缓存；清缓存应在 UIController.ApplyTheme() 统一处理。
    /// </summary>
    public static class ThemeManager
    {
        public static Theme Current { get; private set; } = new Theme();
        
        // ★★★ 修改：移除 _stringPool，只保留 _colorCache ★★★
        // private static readonly Dictionary<string, string> _stringPool ... (删除)
        private static readonly Dictionary<string, Color> _colorCache = new(32);
        private static readonly object _lock = new object(); 

        public static string ThemeDir => AppPaths.Themes;

        public const string DefaultName = "青瓷";
        internal static readonly string[] Presets = [DefaultName, "晴空", "杏仁", "紫藤", "松墨", "深海", "琥珀", "星云"];
        internal static bool IsPreset(string name) => Presets.Contains(name, StringComparer.OrdinalIgnoreCase);
        private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true };

        // 安装版曾将预设复制到个人目录。只过滤内容与旧版完全一致的文件，保留同名编辑版。
        private static readonly Dictionary<string, string> Retired = new(StringComparer.OrdinalIgnoreCase)
        {
            ["AuroraDream_Purple"] = "0749902353C0183B08B67E53B19101BC6DD28352E1005F05BE16FA15A87A2546",
            ["CyberBlue_Neon"] = "9583E5F4FADE812A75BA75A190A1C088F0EF65515C1BC22FC70663545DC1E188",
            ["DarkFlat_Classic"] = "129907AD899C5285B74FCCD07A5D0DA859DC7D33F72E9E0558DEF4DEC21C20B9",
            ["DarkNeo_Modern"] = "873737780C716B0F1123D365969144C99E8C0FD16A7EF16E8B3B617C8B228984",
            ["DeepOcean_Blue"] = "0976D236347BEC7BF9F1C21F621A21B993825D6BE8E8B31D64CB03B681384B3D",
            ["Dracula_Vampire"] = "4891114ACE62B8AF0A87C8B32B790AB55B898793FB5DA3E4F4A392C7BD014E6D",
            ["LightPure_Elegant"] = "B6998D0729C766411825B9964FBD42D6362BD3C1871F7CDFE19EBDB5516950CD",
            ["MatrixGreen_Terminal"] = "BA9F2E01FE140D25388F6648FC43687BFDF930469869D69C544C1D63F791C9FE",
            ["Mist"] = "2E6C1BE64286E87DB2453539B1119952A6D8402B3DA88669CDC2249286C0C82D",
            ["Monokai_Pro"] = "CB33A943ABF45F75E8322EB7A3C0BB5738E24AD36F0FE7CFCF2F3B3997E5C69E",
            ["Slate"] = "A2FD4984D862C9462295790ADF9573AD0C2118EE6275C06D363F564E8E3D6E7C",
            ["SolarAmber_Warm"] = "4E8A07CDA92FB9F39C7967765C3FF21455AE1B6ECA50BFE56473E18150844C14",
        };

        private static bool IsRetired(string name, string path)
        {
            if (!Retired.TryGetValue(name, out var checksum)) return false;
            var content = File.ReadAllText(path).ReplaceLineEndings("\n");
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))) == checksum;
        }

        public static IEnumerable<string> GetAvailableThemes()
        {
            var custom = new List<string>();
            foreach (var path in Directory.EnumerateFiles(ThemeDir, "*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (IsPreset(name)) continue;
                try { if (!IsRetired(name, path)) custom.Add(name); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return Presets.Concat(custom.Order(StringComparer.CurrentCultureIgnoreCase));
        }

        public static string ResolveName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name) return DefaultName;
            if (IsPreset(name)) return name;
            var path = Path.Combine(ThemeDir, name + ".json");
            try { return File.Exists(path) && !IsRetired(name, path) ? name : DefaultName; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DefaultName; }
        }

        // 编辑器创建新主题时读取内嵌原件。
        internal static Theme ReadPreset(string name)
        {
            using var stream = typeof(ThemeManager).Assembly.GetManifestResourceStream($"Themes.{name}.json")
                ?? throw new FileNotFoundException(name);
            return JsonSerializer.Deserialize<Theme>(stream, Options) ?? throw new JsonException(name);
        }

        internal static Theme Read(string name, bool automatic = false)
        {
            if (automatic)
            {
                return new Theme
                {
                    Name = LanguageManager.T("Menu.Auto"),
                    Layout = new LayoutConfig { ShowTitle = false, Padding = 13, GroupRadius = 9,
                        GroupPadding = 6, GroupSpacing = 29, GroupTitleOffset = 5, ItemGap = 2 },
                    Font = new FontConfig { Item = 9, Group = 10, Value = 11, Title = 11,
                        ValueFamily = "Segoe UI Semibold", Bold = false },
                    Color = SmartColors.Create(true, 195, 10)
                };
            }
            string path = Path.Combine(ThemeDir, name + ".json");
            if (IsPreset(name) && !File.Exists(path)) return ReadPreset(name);
            var theme = JsonSerializer.Deserialize<Theme>(File.ReadAllText(path), Options);
            if (theme?.Layout == null || theme.Color == null || theme.Font == null) throw new JsonException(name);
            return theme;
        }

        public static Theme Load(string name, bool automatic = false)
        {
            Theme theme;
            try { theme = Read(automatic ? DefaultName : ResolveName(name), automatic); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                theme = ReadPreset(DefaultName);
            }
            theme.BuildFonts();
            Current = theme;
            return theme;
        }

        public static Color ParseColor(string colorStr)
        {
            if (string.IsNullOrWhiteSpace(colorStr)) 
                return Color.Transparent;

            // ★★★ 修改：使用 UIUtils 的全局池 ★★★
            string key = UIUtils.Intern(colorStr);
            
            lock (_lock)
            {
                if (_colorCache.TryGetValue(key, out var cached))
                    return cached;
            }

            Color color;
            if (colorStr.StartsWith('#'))
            {
                ReadOnlySpan<char> hex = colorStr.AsSpan(1);
                try {
                    if (hex.Length == 6)
                    {
                        int r = Convert.ToInt32(hex.Slice(0, 2).ToString(), 16);
                        int g = Convert.ToInt32(hex.Slice(2, 2).ToString(), 16);
                        int b = Convert.ToInt32(hex.Slice(4, 2).ToString(), 16);
                        color = Color.FromArgb(r, g, b);
                    }
                    else if (hex.Length == 8)
                    {
                        int a = Convert.ToInt32(hex.Slice(0, 2).ToString(), 16);
                        int r = Convert.ToInt32(hex.Slice(2, 2).ToString(), 16);
                        int g = Convert.ToInt32(hex.Slice(4, 2).ToString(), 16);
                        int b = Convert.ToInt32(hex.Slice(6, 2).ToString(), 16);
                        color = Color.FromArgb(a, r, g, b);
                    }
                    else
                    {
                        color = Color.Transparent;
                    }
                } catch { color = Color.Transparent; }
            }
            else
            {
                color = Color.FromName(colorStr);
            }

            // 🔒 写缓存加锁
            lock (_lock)
            {
                _colorCache[key] = color;
            }
            return color;
        }

        public static void ClearCaches()
        {
            lock (_lock) _colorCache.Clear();
            UIUtils.ClearBrushCache();
        }
    }
}
