using System.Linq;
using SlimMonitor.Core;
using System.Reflection;
using System.Collections.Generic;
namespace SlimMonitor.Core.Actions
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
        private static readonly PropertyInfo[] Editable = typeof(Settings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.CanRead && p.Name is not (
                nameof(Settings.LastAutoNetwork) or nameof(Settings.LastAutoDisk) or nameof(Settings.LatestRelease) or
                nameof(Settings.LastUpdateCheckUtc) or nameof(Settings.ScreenDevice) or nameof(Settings.Position) or
                nameof(Settings.DetectedRamTotalGB) or nameof(Settings.DetectedGpuVramTotalGB) or
                nameof(Settings.MaxLimitTipShown) or nameof(Settings.SessionUploadBytes) or nameof(Settings.SessionDownloadBytes)))
            .ToArray();

        public static void Merge(Settings live, Settings draft)
        {
            if (live == null || draft == null) return;
            draft.Normalize();

            foreach (var p in Editable)
            {
                if (p.Name.StartsWith("RecordedMax", StringComparison.Ordinal) && p.Name != nameof(Settings.RecordedMaxFps)) continue;
                if (p.Name == nameof(Settings.ManualLimits))
                {
                    live.ManualLimits = new(draft.ManualLimits);
                    continue;
                }
                
                // 2. 特殊处理集合类型
                if (p.Name == nameof(Settings.MonitorItems))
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
                if (p.Name == nameof(Settings.Thresholds))
                {
                    // 阈值是 Class 类型 (ThresholdsSet)，必须深拷贝
                    live.Thresholds = draft.Thresholds.Copy();
                    continue;
                }
                // 3. 特殊处理字典类型
                if (p.Name == nameof(Settings.HiddenGroupTitles))
                {
                    live.HiddenGroupTitles = new(draft.HiddenGroupTitles, StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                if (p.Name == nameof(Settings.GroupAliases))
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
            var safeWorkingList = workingList.Select(item => item.Copy()).ToList();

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
