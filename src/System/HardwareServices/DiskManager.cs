using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.Core;

namespace SlimMonitor.SystemServices
{
    public class DiskManager
    {
        // ★★★ [新增] 2. 记录每个硬盘最后一次活跃的时间 (用于判断是否深睡)
        private Dictionary<IHardware, long> _diskLastActiveTime = new Dictionary<IHardware, long>();
        // 磁盘智能缓存
        private IHardware? _cachedDiskHw;
        private long _lastDiskScan;
        // ★★★ [新增] 静态缓存：避免 DriveInfo 重复创建 ★★★
        private readonly Dictionary<string, DriveInfo> _driveInfoCache = new();

        public void ClearCache()
        {
            _diskLastActiveTime.Clear();
            _cachedDiskHw = null;
            // 可以选择清理 DriveInfo 缓存，也可以保留（因为它通常不变）
            _driveInfoCache.Clear();
        }

        // ===========================================================
        // 更新逻辑 (原 UpdateAll 中的部分)
        // ===========================================================
        public void ProcessUpdate(IHardware hw, Settings cfg, bool isSlowScanTick, bool needDiskBgScan, bool selectedSensor = false)
        {
            // 1. 严格遵守首选磁盘锁定
            if (!selectedSensor && !string.IsNullOrEmpty(cfg.PreferredDisk) &&
                !HardwareScanner.Matches(hw, cfg.PreferredDisk))
            {
                return;
            }

            // 初始化活跃时间记录
            if (!_diskLastActiveTime.ContainsKey(hw)) _diskLastActiveTime[hw] = Environment.TickCount64;

            // 判断是否是当前 UI 上显示的那个盘
            bool isTarget = (_cachedDiskHw != null && hw == _cachedDiskHw) ||
                            HardwareScanner.Matches(hw, cfg.LastAutoDisk) ||
                            HardwareScanner.Matches(hw, cfg.PreferredDisk);
            
            bool shouldUpdate = false;
            double idleMinutes = (Environment.TickCount64 - _diskLastActiveTime[hw]) / 60000d;

            // === 🧠 智能退避核心逻辑 ===
            if (isTarget)
            {
                shouldUpdate = true;
            }
            else
            {
                // B. 如果是后台盘（比如你的 E 盘）：
                if (idleMinutes > 5) shouldUpdate = selectedSensor && needDiskBgScan; // [💤 深睡模式]
                else if (idleMinutes > 1) { if (needDiskBgScan) shouldUpdate = true; } // [❄️ 冷却模式]
                else { if (isSlowScanTick) shouldUpdate = true; } // [🔥 活跃模式]
            }

            // 执行更新
            if (shouldUpdate)
            {
                hw.Update();
                // ★★★ 检查是否有流量，如果有，重置活跃计时器 ★★★
                bool hasTraffic = false;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType == SensorType.Throughput && s.Value.HasValue && s.Value.Value > 1024) // > 1KB/s
                    {
                        hasTraffic = true;
                        break;
                    }
                }
                if (hasTraffic) _diskLastActiveTime[hw] = Environment.TickCount64;
            }
        }

        // ===========================================================
        // 获取最佳磁盘数值 (已简化：Preferred 逻辑已移至 ValueProvider 静态缓存)
        // ===========================================================
        public float? GetBestValue(string key, Computer computer, Settings cfg, Dictionary<string, float> lastValidMap, object syncLock)
        {
            // 1. 运行时缓存 (针对自动选择模式)
            if (key.Length == 11 && key.StartsWith("DISK.", StringComparison.OrdinalIgnoreCase) &&
                char.IsAsciiLetter(key[5]) && key.EndsWith(".Used", StringComparison.OrdinalIgnoreCase))
            {
                string root = key[5] + @":\";
                try
                {
                    if (!_driveInfoCache.TryGetValue(root, out var drive))
                        _driveInfoCache[root] = drive = new DriveInfo(root);
                    return drive.IsReady && drive.TotalSize > 0 ? (float)(100d - 100d * drive.TotalFreeSpace / drive.TotalSize) : null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
            }
            if (_cachedDiskHw != null)
            {
                // ★★★ 【修复 2】存活检查：防止持有僵尸对象的引用 ★★★
                if (!computer.Hardware.Contains(_cachedDiskHw))
                {
                    _cachedDiskHw = null;
                }
                else
                {
                    float? cachedVal = ReadDiskSensor(_cachedDiskHw, key, lastValidMap, syncLock);
                    // 有读写活动或冷却期内，直接返回
                    // ★★★ [新增] 温度支持 ★★★
                    if ((cachedVal.HasValue && cachedVal.Value > 0.1f) || key.Contains("Temp") || Environment.TickCount64 - _lastDiskScan < 10000)
                        return cachedVal;
                }
            }
            if (_cachedDiskHw == null && !string.IsNullOrEmpty(cfg.LastAutoDisk))
            {
                var savedHw = HardwareScanner.Find(computer, cfg.LastAutoDisk, h => h.HardwareType == HardwareType.Storage);
                if (savedHw != null)
                {
                    _cachedDiskHw = savedHw;
                    _lastDiskScan = Environment.TickCount64;
                    return ReadDiskSensor(savedHw, key, lastValidMap, syncLock);
                }
            }

            // C. 全盘扫描
            string sysPrefix = "";
            try { sysPrefix = Path.GetPathRoot(Environment.SystemDirectory)?.Substring(0, 2) ?? ""; } catch (Exception ex) { DiagnosticsLog.Write("Disk.Root", ex); }

            IHardware? bestHw = null;
            double bestScore = double.MinValue;
            ISensor? bestTarget = null;

            foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Storage))
            {
                bool isSystem = !string.IsNullOrEmpty(sysPrefix) && (SensorMap.Has(hw.Name, sysPrefix) || hw.Sensors.Any(s => SensorMap.Has(s.Name, sysPrefix)));
                ISensor? read = null, write = null;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Throughput) continue;
                    if (SensorMap.Has(s.Name, "read")) read ??= s;
                    if (SensorMap.Has(s.Name, "write")) write ??= s;
                }
                if (read == null && write == null) continue;

                double score = (read?.Value ?? 0) + (write?.Value ?? 0);
                if (isSystem) score += 1e9; // 系统盘优先

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHw = hw;
                    bestTarget = key switch { "DISK.Read" => read, "DISK.Write" => write, _ => null };
                }
            }

            // D. 更新缓存
            if (bestHw != null)
            {
                _cachedDiskHw = bestHw;
                _lastDiskScan = Environment.TickCount64;
                
                // ★★★ [新增] 记住这次的选择 ★★★
                if (cfg.LastAutoDisk != HardwareScanner.Id(bestHw))
                {
                    cfg.LastAutoDisk = HardwareScanner.Id(bestHw);
                    cfg.AutoDeviceChanged = true;
                }
            }

            if (bestTarget?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            
            // ★★★ [新增] 温度支持补漏 ★★★
            if (key == "DISK.Temp" && bestHw != null) return ReadDiskSensor(bestHw, key, lastValidMap, syncLock);

            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }

        public static ISensor? FindBestTempSensor(IHardware hw)
        {
            ISensor? best = null;
            foreach (var s in hw.Sensors)
            {
                if (s.SensorType == SensorType.Temperature)
                {
                    // 排除干扰项
                    if (s.Name.IndexOf("warning", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        s.Name.IndexOf("critical", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    if (HardwareRules.Has(s.Name, "Composite")) return s;
                    if (best == null || s.Name.Equals("Temperature", StringComparison.OrdinalIgnoreCase)) best = s;
                }
            }
            return best;
        }

        private float? ReadDiskSensor(IHardware hw, string key, Dictionary<string, float> lastValidMap, object syncLock)
        {
            // ★★★ [新增] 温度支持 ★★★
            if (key == "DISK.Temp")
            {
                var best = FindBestTempSensor(hw);
                if (best != null) return SafeRead(best, key, lastValidMap, syncLock);
                return null;
            }

            foreach (var s in hw.Sensors)
            {
                if (s.SensorType != SensorType.Throughput) continue;
                if (key == "DISK.Read" && SensorMap.Has(s.Name, "read")) return SafeRead(s, key, lastValidMap, syncLock);
                if (key == "DISK.Write" && SensorMap.Has(s.Name, "write")) return SafeRead(s, key, lastValidMap, syncLock);
            }
            return SafeRead(null, key, lastValidMap, syncLock);
        }

        private float? SafeRead(ISensor? s, string key, Dictionary<string, float> lastValidMap, object syncLock)
        {
            if (s?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }
    }
}