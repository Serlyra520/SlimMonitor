using System.Linq;
using SlimMonitor.src.Core;
using System.Reflection;
using System.Collections.Generic;
namespace SlimMonitor.src.Core.Actions
{
    /// <summary>
    /// 封装所有修改 Settings 对象的逻辑。
    /// 支持草稿/提交 (Draft/Commit) 架构。
    /// 使用反射的简化版本。
    /// </summary>
    public static class SettingsChanger
    {
        /// <summary>
        /// 使用反射将草稿设置 (Draft) 合并到实时设置 (Live) 中。
        /// 保留在黑名单中定义的仅运行时属性。
        /// </summary>
        public static void Merge(Settings live, Settings draft)
        {
            if (live == null || draft == null) return;

            // 不应被草稿覆盖的属性黑名单 (运行时数据)
            //这些值由后台逻辑自动更新。如果不在黑名单中，当你打开设置窗口时（Draft 状态）它们可能已经发生了变化
            var runtimeProps = new HashSet<string>
            {
                
                // 其他运行时状态
                "LastAutoNetwork", "LastAutoDisk", "LatestRelease", "LastUpdateCheckUtc",
                "ScreenDevice", "Position", "MaxLimitTipShown",
                
                // 流量统计 (累加值)
                "TotalUpload", "TotalDownload",
                "SessionUploadBytes", "SessionDownloadBytes",
                
                // 时间戳
                "LastAutoSaveTime", "LastAlertTime"
            };

            var props = typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            foreach (var p in props)
            {
                if (!p.CanWrite || !p.CanRead) continue;
                
                // 1. 跳过黑名单中的运行时属性
                if (runtimeProps.Contains(p.Name)) continue;
                // 从打开窗口到点击应用之间，实时采样可能已确认更高的峰值。
                if (p.Name.StartsWith("RecordedMax", StringComparison.Ordinal) && p.Name != nameof(Settings.RecordedMaxFps)) continue;
                if (p.Name == nameof(Settings.ManualLimits))
                {
                    live.ManualLimits = new(draft.ManualLimits);
                    continue;
                }
                
                // 2. 特殊处理集合类型
                if (p.Name == "MonitorItems")
                {
                    UpdateMonitorList(live, draft.MonitorItems);
                    continue;
                }
                if (p.Name == nameof(Settings.CanvasPresets))
                {
                    live.CanvasPresets = draft.CanvasPresets.ToDictionary(pair => pair.Key, pair => pair.Value.Copy());
                    continue;
                }
                if (p.Name == nameof(Settings.DefaultCanvas))
                {
                    live.DefaultCanvas = draft.DefaultCanvas.Copy();
                    continue;
                }
                if (p.Name == "Thresholds")
                {
                    // 阈值是 Class 类型 (ThresholdsSet)，必须深拷贝
                    var json = System.Text.Json.JsonSerializer.Serialize(draft.Thresholds);
                    live.Thresholds = System.Text.Json.JsonSerializer.Deserialize<ThresholdsSet>(json) ?? new ThresholdsSet();
                    continue;
                }
                // 3. 特殊处理字典类型
                 if (p.Name == "GroupAliases")
                {
                     live.GroupAliases = new Dictionary<string, string>(draft.GroupAliases);
                     continue;
                }

                // 3. 默认：直接复制
                // 处理所有 bool, int, string, enum 等类型
                var val = p.GetValue(draft);
                p.SetValue(live, val);
            }
        }

        /// <summary>
        /// 基于 UI 的工作列表更新目标 Settings 对象中的 MonitorItems 列表。
        /// </summary>
        public static void UpdateMonitorList(Settings target, List<MonitorItemConfig> workingList)
        {
            if (target == null || workingList == null) return;

            // ★★★ 1. 深拷贝 Draft 列表，断开引用 ★★★
            // 防止修改 Draft 属性时直接影响 Live 对象
            var json = System.Text.Json.JsonSerializer.Serialize(workingList);
            var safeWorkingList = System.Text.Json.JsonSerializer.Deserialize<List<MonitorItemConfig>>(json) 
                                  ?? new List<MonitorItemConfig>();

            // 合并逻辑
            var activeKeys = new HashSet<string>(target.MonitorItems.Select(x => x.Key));
            
            // 3. 获取配置中存在的项 (保留 UI 排序/更改)
            var mergedList = safeWorkingList.Where(x => x.IsExtension || activeKeys.Contains(x.Key)).ToList();

            // 4. 添加配置中出现但工作列表中缺失的新项 
            var workingKeys = new HashSet<string>(safeWorkingList.Select(x => x.Key));
            var newItems = target.MonitorItems.Where(x => !x.IsExtension && !workingKeys.Contains(x.Key)).ToList();
            
            if (newItems.Count > 0)
            {
                mergedList.AddRange(newItems);
            }
            
            target.MonitorItems = mergedList;
        }

    }
}
