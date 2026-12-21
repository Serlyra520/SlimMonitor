using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using SlimMonitor.Core;

namespace SlimMonitor
{
    public static class SettingsHelper
    {
        // Cache path
        private static readonly string _cachedPath = Path.Combine(AppPaths.Data, "settings.json");
        private static readonly string _backupPath = Path.Combine(AppPaths.Data, "settings.json.bak");
        private static readonly string _tempPath = Path.Combine(AppPaths.Data, $"settings.{Environment.ProcessId}.tmp");
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
        private static readonly object _ioLock = new object();
        public static string FilePath => _cachedPath;

        // Global block save lock
        public static volatile bool GlobalBlockSave;

        // 首次启动和重置使用此配置。升级时即使旧文件缺少部分字段，也保留原来的行为。
        internal static Settings CreateInitial() => new()
        {
            ClickThrough = true,
            LogEnabled = true,
            Thresholds = { DataDownMB = { Crit = 5096 } }
        };

        public static Settings Load(bool forceReload = false)
        {
            Settings s;
            lock (_ioLock)
            {
                s = TryLoadFile(FilePath) ?? TryLoadFile(_backupPath) ?? CreateInitial();
            }

            s.Language = LanguageManager.Normalize(s.Language);
            s.Skin = ThemeManager.ResolveName(s.Skin);
            HardwareCalibration.Normalize(s);
            if (s.GroupAliases == null) s.GroupAliases = new Dictionary<string, string>();

            // 1. Check if new install
            if (s.MonitorItems == null || s.MonitorItems.Count == 0)
            {
                s.InitDefaultItems();
            }
            else
            {
                // 2. Version check
                bool isLegacyConfig = s.MonitorItems.All(x => x.TaskbarSortIndex == 0);

                if (isLegacyConfig)
                {
                    s.RebuildAndMigrateSettings();
                }
                else
                {
                    s.CheckAndAppendMissingItems();
                }
            }

            // [Fix] Removed redundant SyncToLanguage call. 
            // Caller (AppActions.ApplyAllSettings) is responsible for syncing language state.
            // s.SyncToLanguage();
            
            // [Migration] 兼容老用户：如果未设置 PresetStyle (-1)，根据旧的 FontSize 推断  
            // 未来1.2.9几个版本后，将TaskbarPresetStyle 默认配置改成1即可
            if (s.TaskbarPresetStyle == -1)
            {
                // 9.0pt => 小字模式(0), 其他 => 大字模式(1)
                s.TaskbarPresetStyle = (Math.Abs(s.TaskbarFontSize - Settings.DEFAULT_TB_SIZE_REGULAR) < 0.1f) ? 0 : 1;
            }

            if (s.MainFormDoubleClickAction is < 0 or > 3) s.MainFormDoubleClickAction = 0;
            if (s.TaskbarDoubleClickAction is < 0 or > 3) s.TaskbarDoubleClickAction = 0;
            s.InternAllStrings();
            var keys = s.MonitorItems!.Select(m => m.Key).ToHashSet();
            CanvasLayout Restore(CanvasLayout? layout)
            {
                layout?.Items?.RemoveAll(item => item == null || !keys.Contains(item.Key));
                if (layout?.Items is not { Count: > 0 }) return new CanvasLayout();
                layout.Fit();
                return layout;
            }
            s.DefaultCanvas = Restore(s.DefaultCanvas);
            s.CanvasPresets.Remove("");
            foreach (var name in s.CanvasPresets.Keys.ToArray()) s.CanvasPresets[name] = Restore(s.CanvasPresets[name]);
            return s;
        }

        private static long _generation;

        // 在配置所属线程生成快照。后台写盘若已被后续保存或重置替代则丢弃。
        public static void Save(this Settings settings, bool background = false)
        {
            if (GlobalBlockSave) return;
            try
            {
                string json;
                long generation;
                lock (settings)
                {
                    json = JsonSerializer.Serialize(settings, Options);
                    generation = Interlocked.Increment(ref _generation);
                }
                void Write()
                {
                    lock (_ioLock)
                    {
                        if (GlobalBlockSave || generation != Interlocked.Read(ref _generation)) return;
                        try { AtomicWrite(json); }
                        catch (Exception ex) { DiagnosticsLog.Write("Settings.Write", ex); }
                        finally { CleanupTempFile(); }
                    }
                }
                if (background) _ = Task.Run(Write);
                else Write();
            }
            catch (Exception ex) { DiagnosticsLog.Write("Settings.Save", ex); }
        }

        public static void DeleteStoredSettings()
        {
            lock (_ioLock)
            {
                Interlocked.Increment(ref _generation);
                DeleteFileIfExists(FilePath);
                DeleteFileIfExists(_backupPath);
                DeleteFileIfExists(_tempPath);
            }
        }

        private static Settings? TryLoadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;

                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<Settings>(json, Options) ?? throw new JsonException("Null settings");
            }
            catch (Exception ex)
            {
                DiagnosticsLog.Write("Settings.Load", ex);
                return null;
            }
        }

        private static void AtomicWrite(string json)
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_tempPath, json);

            if (File.Exists(FilePath))
            {
                try { File.Copy(FilePath, _backupPath, true); }
                catch (Exception ex) { DiagnosticsLog.Write("Settings.Backup", ex); }
            }

            File.Move(_tempPath, FilePath, true);
        }

        private static void CleanupTempFile() => AtomicFile.Cleanup(_tempPath);

        private static void DeleteFileIfExists(string path)
        {
            if (File.Exists(path)) File.Delete(path);
        }

        public static void InitDefaultItems(this Settings settings)
        {
            settings.MonitorItems =
            [
                new() { Key = "DASH.HOST", SortIndex = 7, TaskbarSortIndex = 1100, VisibleInPanel = false, HideTaskbarLabel = true },
                new() { Key = "DASH.Time", SortIndex = 8, TaskbarSortIndex = 1200, VisibleInPanel = false, HideTaskbarLabel = true },
                new() { Key = "DASH.Uptime", SortIndex = 9, TaskbarSortIndex = 1300, VisibleInPanel = false, HideTaskbarLabel = true },
                new() { Key = "DASH.IP", SortIndex = 10, TaskbarSortIndex = 1400, VisibleInPanel = false, HideTaskbarLabel = true },
                new() { Key = "CPU.Load", SortIndex = 0, TaskbarSortIndex = 201, VisibleInPanel = true, VisibleInTaskbar = true },
                new() { Key = "CPU.Temp", SortIndex = 1, TaskbarSortIndex = 202, VisibleInPanel = true, VisibleInTaskbar = true },
                new() { Key = "CPU.Clock", SortIndex = 2, TaskbarSortIndex = 203, VisibleInPanel = false },
                new() { Key = "CPU.Power", SortIndex = 3, TaskbarSortIndex = 204, VisibleInPanel = true },
                new() { Key = "CPU.Voltage", SortIndex = 4, TaskbarSortIndex = 205, VisibleInPanel = false },
                new() { Key = "CPU.Fan", SortIndex = 5, TaskbarSortIndex = 206, VisibleInPanel = false },
                new() { Key = "CPU.Pump", SortIndex = 6, TaskbarSortIndex = 207, VisibleInPanel = false },
                new() { Key = "GPU.Load", SortIndex = 11, TaskbarSortIndex = 301, VisibleInPanel = true, VisibleInTaskbar = true },
                new() { Key = "GPU.Temp", SortIndex = 12, TaskbarSortIndex = 302, VisibleInPanel = true },
                new() { Key = "GPU.Clock", SortIndex = 13, TaskbarSortIndex = 303, VisibleInPanel = false },
                new() { Key = "GPU.Power", SortIndex = 14, TaskbarSortIndex = 304, VisibleInPanel = true },
                new() { Key = "GPU.Fan", SortIndex = 15, TaskbarSortIndex = 305, VisibleInPanel = false },
                new() { Key = "GPU.VRAM", SortIndex = 16, TaskbarSortIndex = 306, VisibleInPanel = true },
                new() { Key = "MEM.Load", SortIndex = 17, TaskbarSortIndex = 401, VisibleInPanel = true, VisibleInTaskbar = true },
                new() { Key = "FPS", SortIndex = 18, TaskbarSortIndex = 402, VisibleInPanel = true, UserLabel = "FPS", HidePanelUnit = true },
                new() { Key = "MOBO.Temp", SortIndex = 19, TaskbarSortIndex = 403, VisibleInPanel = false },
                new() { Key = "DISK.Temp", SortIndex = 20, TaskbarSortIndex = 404, VisibleInPanel = false },
                new() { Key = "CASE.Fan", SortIndex = 21, TaskbarSortIndex = 405, VisibleInPanel = false },
                new() { Key = "BAT.Percent", SortIndex = 22, TaskbarSortIndex = 501, VisibleInPanel = false },
                new() { Key = "BAT.Power", SortIndex = 23, TaskbarSortIndex = 502, VisibleInPanel = false },
                new() { Key = "BAT.Voltage", SortIndex = 24, TaskbarSortIndex = 503, VisibleInPanel = false },
                new() { Key = "BAT.Current", SortIndex = 25, TaskbarSortIndex = 504, VisibleInPanel = false },
                new() { Key = "DISK.Read", SortIndex = 26, TaskbarSortIndex = 601, VisibleInPanel = false },
                new() { Key = "DISK.Write", SortIndex = 27, TaskbarSortIndex = 602, VisibleInPanel = false },
                new() { Key = "NET.Up", SortIndex = 28, TaskbarSortIndex = 701, VisibleInPanel = false, VisibleInTaskbar = true },
                new() { Key = "NET.Down", SortIndex = 29, TaskbarSortIndex = 702, VisibleInPanel = false, VisibleInTaskbar = true },
                new() { Key = "DATA.DayUp", SortIndex = 30, TaskbarSortIndex = 801, VisibleInPanel = false },
                new() { Key = "DATA.DayDown", SortIndex = 31, TaskbarSortIndex = 802, VisibleInPanel = false },
            ];
        }
        // [Sync] 同步到语言设置
        // 作用：将配置中的组别名和监控项标签同步到语言管理器
        // 注意：这会清除所有当前的语言覆盖
        public static void SyncToLanguage(this Settings settings)
        {
            LanguageManager.ClearOverrides();
            if (settings.GroupAliases != null)
            {
                foreach (var kv in settings.GroupAliases)
                    LanguageManager.SetOverride(UIUtils.Intern("Groups." + kv.Key), kv.Value);
            }
            if (settings.MonitorItems != null)
            {
                foreach (var item in settings.MonitorItems)
                {
                    if (item.Source != null)
                    {
                        LanguageManager.SetOverride(item.CachedItemsKey, item.DefaultLabel);
                        LanguageManager.SetOverride("Short." + item.Key, item.DefaultShort);
                    }
                    if (!string.IsNullOrEmpty(item.UserLabel))
                        LanguageManager.SetOverride(UIUtils.Intern("Items." + item.Key), item.UserLabel);
                }
            }
        }

        // Cache for standard keys to avoid repeated allocations
        private static readonly Lazy<HashSet<string>> _standardKeys = new Lazy<HashSet<string>>(() => 
        {
            var s = new Settings();
            s.InitDefaultItems();
            return new HashSet<string>(s.MonitorItems.Select(x => x.Key), StringComparer.OrdinalIgnoreCase);
        });

        public static HashSet<string> GetStandardKeys() => _standardKeys.Value;

        public static void InternAllStrings(this Settings settings)
        {
            var standardKeys = GetStandardKeys();
            settings.MonitorItems.RemoveAll(item => item == null || (!standardKeys.Contains(item.Key) && !item.IsExtension));

            settings.PreferredDisk = UIUtils.Intern(settings.PreferredDisk);
            settings.LastAutoDisk = UIUtils.Intern(settings.LastAutoDisk);
            settings.PreferredNetwork = UIUtils.Intern(settings.PreferredNetwork);
            settings.LastAutoNetwork = UIUtils.Intern(settings.LastAutoNetwork);
            settings.PreferredGpu = UIUtils.Intern(settings.PreferredGpu);
            
            settings.PreferredCpuFan = UIUtils.Intern(settings.PreferredCpuFan);
            settings.PreferredCpuPump = UIUtils.Intern(settings.PreferredCpuPump);
            settings.PreferredCaseFan = UIUtils.Intern(settings.PreferredCaseFan);
            settings.PreferredMoboTemp = UIUtils.Intern(settings.PreferredMoboTemp);
            
            settings.TaskbarFontFamily = UIUtils.Intern(settings.TaskbarFontFamily);
        }

        public static void RebuildAndMigrateSettings(this Settings settings)
        {
            // 1. 获取最新版本的标准清单 (确保包含新版本增加的监控项)
            var temp = new Settings();
            temp.InitDefaultItems();
            var migratedList = temp.MonitorItems;

            // 2. 遍历新标准清单，回填用户的个性化设置
            foreach (var newItem in migratedList)
            {
                var oldItem = settings.MonitorItems.FirstOrDefault(x => x.Key.Equals(newItem.Key, StringComparison.OrdinalIgnoreCase));
                if (oldItem != null)
                {
                    newItem.VisibleInPanel = oldItem.VisibleInPanel;
                    newItem.VisibleInTaskbar = oldItem.VisibleInTaskbar;
                    newItem.HidePanelLabel = oldItem.HidePanelLabel;
                    newItem.HidePanelUnit = oldItem.HidePanelUnit;
                    newItem.HideTaskbarLabel = oldItem.HideTaskbarLabel;
                    newItem.HideTaskbarUnit = oldItem.HideTaskbarUnit;
                    newItem.UserLabel = oldItem.UserLabel;
                    newItem.TaskbarLabel = oldItem.TaskbarLabel;
                    newItem.UnitPanel = oldItem.UnitPanel;
                    newItem.UnitTaskbar = oldItem.UnitTaskbar;
                }
                // 数据修复：老版本没有 TaskbarSortIndex，默认初始化
                if (newItem.TaskbarSortIndex == 0) newItem.TaskbarSortIndex = newItem.SortIndex;
            }

            migratedList.AddRange(settings.MonitorItems.Where(m => m.IsExtension));
            settings.MonitorItems = migratedList;
        }

        public static void CheckAndAppendMissingItems(this Settings settings)
        {
            var temp = new Settings();
            temp.InitDefaultItems();
            var defaultList = temp.MonitorItems;
            
            // 找出缺失项 (保持 DefaultList 的相对顺序)
            var existing = settings.MonitorItems.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            if (defaultList.All(m => existing.ContainsKey(m.Key))) return;
            var inserts = new Dictionary<MonitorItemConfig, List<MonitorItemConfig>>();
            var leading = new List<MonitorItemConfig>();
            var next = leading;
            foreach (var item in defaultList)
            {
                if (existing.TryGetValue(item.Key, out var anchor)) inserts[anchor] = next = new();
                else next.Add(item);
            }
            List<MonitorItemConfig> Ordered(bool bar)
            {
                var result = new List<MonitorItemConfig>();
                result.AddRange(leading.Where(m => !bar || m.TaskbarSortIndex <= 1000));
                foreach (var item in settings.MonitorItems.OrderBy(m => bar ? m.TaskbarSortIndex : m.SortIndex))
                {
                    result.Add(item);
                    if (inserts.TryGetValue(item, out var additions)) result.AddRange(additions);
                }
                if (bar) result.AddRange(leading.Where(m => m.TaskbarSortIndex > 1000));
                for (int i = 0; i < result.Count; i++)
                    if (bar) result[i].TaskbarSortIndex = i + 1;
                    else result[i].SortIndex = i;
                return result;
            }
            Ordered(true);
            settings.MonitorItems = Ordered(false);
        }

        public static Settings.TBStyle GetStyle(this Settings settings)
        {
            // 如果开启了自定义布局，完全使用自定义参数
            if (settings.TaskbarCustomLayout) return new Settings.TBStyle {
                Font = settings.TaskbarFontFamily, Size = settings.TaskbarFontSize, Bold = settings.TaskbarFontBold,
                Gap = settings.TaskbarItemSpacing, Inner = settings.TaskbarInnerSpacing, VOff = settings.TaskbarVerticalPadding
            };

            // 如果未开启自定义布局，使用标准布局参数
            bool isSmall = settings.TaskbarPresetStyle == 0; // 0 = Regular/Small, 1 = Bold/Big

            return new Settings.TBStyle {
                Font = Settings.DEFAULT_TB_FONT, 
                Size = isSmall ? Settings.DEFAULT_TB_SIZE_REGULAR : Settings.DEFAULT_TB_SIZE_BOLD,
                Bold = !isSmall,
                Gap = Settings.DEFAULT_TB_GAP, 
                Inner = isSmall ? Settings.DEFAULT_TB_INNER_REGULAR : Settings.DEFAULT_TB_INNER_BOLD, 
                VOff = Settings.DEFAULT_TB_VOFF 
            };
        }

        public static bool IsAnyEnabled(this Settings settings, string keyPrefix)
        {
            foreach (var item in settings.MonitorItems)
                if (item.Key.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase) &&
                    (settings.ShowTaskbar && item.VisibleInTaskbar || settings.OnPanel(item))) return true;
            return false;
        }

        internal static void SaveMaxRecordsIfDue(this Settings settings)
        {
            if (settings.MaxRecordsChanged && Environment.TickCount64 - settings.LastAutoSaveTick > 30000)
            {
                settings.Save(background: true);
                settings.MaxRecordsChanged = false;
                settings.LastAutoSaveTick = Environment.TickCount64;
            }
        }
    }
}
