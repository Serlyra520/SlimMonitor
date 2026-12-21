using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.Core;

namespace SlimMonitor.SystemServices
{
    public class HardwareValueProvider : IDisposable
    {
        private readonly Computer _computer;
        private readonly Settings _cfg;
        private readonly SensorMap _sensorMap;
        private readonly NetworkManager _networkManager;
        private readonly DiskManager _diskManager;
        private readonly FpsCounter _fpsCounter;
        private readonly object _lock;
        private readonly Dictionary<string, float> _lastValidMap; 
        
        // 子服务与处理器
        private readonly PerformanceCounterManager _perfManager;
        private readonly ComponentProcessor _componentProcessor;
        private readonly NvidiaMetrics _nvidia = new();

        // Tick 级智能缓存 (防止同帧重复计算)
        private readonly Dictionary<string, float> _tickCache = new();
        internal readonly Dictionary<string, float> FreshReadings = new();

        // 对象级缓存：(Sensor对象)
        private Dictionary<string, ISensor> _manualSensorCache = new();




        // 配置版本追踪，用于自动触发预热
        private string _lastPrefCpuFan = "";
        private string _lastPrefCpuPump = "";
        private string _lastPrefCaseFan = "";
        private string _lastPrefMoboTemp = "";
        private string _lastPrefDisk = "";
        private string _lastPrefNet = "";
        private string _lastBattery = "";
        private string _lastPrefGpu = "";
        
        public HardwareValueProvider(Computer c, Settings s, SensorMap map, NetworkManager net, DiskManager disk, FpsCounter fpsCounter,PerformanceCounterManager perfManager, object syncLock, Dictionary<string, float> lastValid)
        {
            _computer = c;
            _cfg = s;
            _sensorMap = map;
            _networkManager = net;
            _diskManager = disk;
            _fpsCounter = fpsCounter;
            _perfManager = perfManager;
            _lock = syncLock;
            _lastValidMap = lastValid;

            // 初始化子服务
            _componentProcessor = new ComponentProcessor(c, map);
        }

        // 读取硬件树和发布映射受同一把硬件锁保护。
        public void PreCacheAllSensors(SensorMap map)
        {
            lock (_lock)
            {
                var cache = map.GetInternalMap();
                _lastPrefCpuFan = _cfg.PreferredCpuFan;
                _lastPrefCpuPump = _cfg.PreferredCpuPump;
                _lastPrefCaseFan = _cfg.PreferredCaseFan;
                _lastPrefMoboTemp = _cfg.PreferredMoboTemp;
                _lastPrefDisk = _cfg.PreferredDisk;
                _lastPrefNet = _cfg.PreferredNetwork;
                _lastPrefGpu = _cfg.PreferredGpu;
                _lastBattery = _cfg.PreferredBattery;
                if (!HardwareScanner.Automatic(_lastPrefMoboTemp))
                {
                    var sensors = _computer.Hardware.SelectMany(hw => HardwareScanner.BoardSensors(hw, SensorType.Temperature));
                    cache.Remove("MOBO.Temp");
                    if (HardwareScanner.Resolve(sensors, _computer, _lastPrefMoboTemp) is { } selected)
                        cache["MOBO.Temp"] = selected;
                }
                if (HardwareScanner.Find(_computer, _lastPrefDisk, hw => hw.HardwareType == HardwareType.Storage) is { } disk)
                {
                    foreach (var sensor in disk.Sensors.Where(s => s.SensorType == SensorType.Throughput))
                    {
                        if (HardwareRules.Has(sensor.Name, "read")) cache["DISK.Read"] = sensor;
                        if (HardwareRules.Has(sensor.Name, "write")) cache["DISK.Write"] = sensor;
                    }
                    if (DiskManager.FindBestTempSensor(disk) is { } temp) cache["DISK.Temp"] = temp;
                }
                if (HardwareScanner.Find(_computer, _lastPrefNet, hw => hw.HardwareType == HardwareType.Network) is { } net)
                    foreach (var sensor in net.Sensors.Where(s => s.SensorType == SensorType.Throughput))
                        if (NetworkManager.Direction(sensor.Name) is string key) cache[key] = sensor;

                _manualSensorCache = cache;
                _tickCache.Clear();
                _componentProcessor.ClearCache();
            }
        }

        public void ClearCache()
        {
            lock (_lock)
            {
                _nvidia.Dispose();
                _manualSensorCache.Clear();
                _tickCache.Clear();
                _componentProcessor.ClearCache();
            }
        }

        /// <summary>
        /// 每一轮更新开始时的准备工作（清空帧缓存、检查配置变更、更新电源状态）
        /// </summary>
        public void OnUpdateTickStarted()
        {
            lock (_lock)
            {
                _tickCache.Clear();

                bool gpu = _lastPrefGpu != _cfg.PreferredGpu;
                bool fan = _lastPrefCpuFan != _cfg.PreferredCpuFan || _lastPrefCpuPump != _cfg.PreferredCpuPump ||
                    _lastPrefCaseFan != _cfg.PreferredCaseFan;
                bool disk = _lastPrefDisk != _cfg.PreferredDisk, net = _lastPrefNet != _cfg.PreferredNetwork;
                bool battery = _lastBattery != _cfg.PreferredBattery;
                if (!battery && !gpu && !fan && !disk && !net && _lastPrefMoboTemp == _cfg.PreferredMoboTemp) return;
                if (gpu || fan || battery) _sensorMap.Rebuild(_computer, _cfg);
                if (gpu) { _cfg.DetectedGpuVramTotalGB = 0; _nvidia.Dispose(); }
                if (disk) _diskManager.ClearCache();
                if (net) _networkManager.ClearCache();
                _lastValidMap.Clear();
                PreCacheAllSensors(_sensorMap);
            }
        }

        internal static float VramCapacity(float total) => total >= 10485760 ? total / 1073741824f : total / 1024f;

        public float? GetStartupValue(string key)
        {

            bool useCounter = _cfg.UseWinPerCounters && _perfManager.IsInitialized;
            if (!useCounter && key != "MEM.Load") return null;

            if (key == "CPU.Load")
            {
                var cpuLoad = _perfManager.GetCpuLoad();
                return cpuLoad.HasValue ? Math.Clamp(cpuLoad.Value, 0f, 100f) : null;
            }

            if (key == "CPU.Clock")
            {
                return _perfManager.GetCpuFreq();
            }

            if (key == "MEM.Load")
            {
                var memData = _perfManager.GetMemoryData();
                if (memData.Load.HasValue && _cfg.DetectedRamTotalGB <= 0 && _perfManager.TotalMemoryGB > 0.1f)
                {
                    _cfg.DetectedRamTotalGB = _perfManager.TotalMemoryGB;
                }
                return memData.Load;
            }

            if (key == "DISK.Read") return _perfManager.GetDiskRead();
            if (key == "DISK.Write") return _perfManager.GetDiskWrite();
            if (key == "DISK.Activity")
            {
                var diskActive = _perfManager.GetDiskActive();
                return diskActive.HasValue ? Math.Clamp(diskActive.Value, 0f, 100f) : null;
            }

            return null;
        }

        public float? GetValue(string key)
        {
            lock (_lock)
            {
                if (_tickCache.TryGetValue(key, out float cachedVal)) return cachedVal;



                // 定义临时结果变量
                float? result = null;
                bool skipGenericFallback = false;
                
                // ★★★ [核心逻辑] 全局开关判断：只有当开关开启，且管理器已初始化成功时，才尝试走计数器 ★★★
                // 这里的 UseWindowsPerformanceCounters 对应 Step 1 中 Settings 新增的属性
                bool useCounter = _cfg.UseWinPerCounters && _perfManager.IsInitialized;

                // ★★★ [终极优化] 使用 switch 替代 if-else 链，实现 O(1) 哈希跳转 ★★★
                switch (key)
                {
                    // 1. CPU.Load
                    case "CPU.Load":
                        if (useCounter)
                        {
                            result = _perfManager.GetCpuLoad();
                            if (result.HasValue && result.Value > 100f) result = 100f;
                        }

                        if (result == null)
                        {
                            // [Fix] 优先使用 LHM 的 "Total" 聚合传感器（与任务管理器一致）
                            // 然后才回退到各核心平均值计算
                            if (_manualSensorCache.TryGetValue("CPU.Load", out var totalSensor) && totalSensor.Value.HasValue)
                            {
                                result = totalSensor.Value.Value;
                            }

                            // 如果 Total 传感器不可用，才回退到核心平均值
                            if (result == null)
                            {
                                result = _componentProcessor.GetCpuLoad();
                            }

                            if (result == null) return null;
                        }
                        break;

                    // 2. CPU.Temp
                    case "CPU.Temp":
                        skipGenericFallback = true;
                        result = _componentProcessor.GetCpuTemp();
                        break;

                    // 6. 内存
                    case "MEM.Load":
                        if (_cfg.UseWinPerCounters && _perfManager.MemoryReady)
                        {
                            var memData = _perfManager.GetMemoryData();
                            if (memData.Load.HasValue)
                            {
                                result = memData.Load.Value;
                                if (_cfg.DetectedRamTotalGB <= 0 && _perfManager.TotalMemoryGB > 0.1f)
                                {
                                    _cfg.DetectedRamTotalGB = _perfManager.TotalMemoryGB;
                                }
                            }
                        }

                        if (result == null)
                        {
                            // 1. 尝试获取基础数据 (Used, Available)
                            // 这是最可靠的数据源，既能算出负载，也能初始化总容量
                            float? usedVal = null;
                            float? availVal = null;
                            if (_manualSensorCache.TryGetValue("MEM.Used", out var u) && u.Value.HasValue) usedVal = u.Value.Value;
                            if (_manualSensorCache.TryGetValue("MEM.Available", out var a) && a.Value.HasValue) availVal = a.Value.Value;

                            // 2. 优先通过计算获取结果 (Used / (Used + Available))
                            // 这种方式能同时确保 Load 百分比和 Total 容量都被正确处理，避免"有负载没容量"的问题
                            if (usedVal.HasValue && availVal.HasValue)
                            {
                                float memTotal = usedVal.Value + availVal.Value;
                                if (memTotal > 0)
                                {
                                    // 初始化总容量 (供容量显示模式使用)
                                    if (_cfg.DetectedRamTotalGB <= 0)
                                    {
                                        _cfg.DetectedRamTotalGB = u?.SensorType == SensorType.SmallData ? memTotal / 1024f : memTotal;
                                    }

                                    // 计算负载百分比
                                    result = (usedVal.Value / memTotal) * 100.0f;
                                }
                            }

                            // 3. 兜底：如果无法计算 (缺 Used/Available)，才尝试读取原生 Load 传感器
                            if (result == null && _manualSensorCache.TryGetValue("MEM.Load", out var sLoad) && sLoad.Value.HasValue)
                            {
                                result = sLoad.Value.Value;
                            }
                        }
                        break;

                    // 7. 显存
                    case "GPU.VRAM":
                        float? used = GetValue("GPU.VRAM.Used");
                        float? total = GetValue("GPU.VRAM.Total");
                        if (used is >= 0 && total is > 0 && float.IsFinite(total.Value) && used <= total)
                        {
                            _cfg.DetectedGpuVramTotalGB = VramCapacity(total.Value);
                            result = used / total * 100f;
                        }
                        else
                        {
                            if (_manualSensorCache.TryGetValue("GPU.VRAM.Load", out var s) && s.Value.HasValue) result = s.Value;
                        }
                        break;

                    // 8. 风扇/泵 (带 Max 记录)
                    case "CPU.Fan":
                    case "CPU.Pump":
                    case "CASE.Fan":
                    case "GPU.Fan":
                        skipGenericFallback = true;
                        if (_manualSensorCache.TryGetValue(key, out var fan)) result = fan.Value;
                        break;

                    // 主板温度
                    case "MOBO.Temp":
                        skipGenericFallback = true;
                        if (_manualSensorCache.TryGetValue(key, out var sMobo))
                        {
                            result = ReadMoboTemperature(sMobo);
                        }
                        break;

                    case "FPS":
                        result = _fpsCounter.GetFps();
                        break;

                    // 电池
                    case "BAT.Percent":
                    case "BAT.Power":
                    case "BAT.Voltage":
                    case "BAT.Current":
                        skipGenericFallback = true;
                        result = BatteryService.GetBatteryValue(key, _manualSensorCache);
                        break;

                    // 默认分支：处理模糊匹配 (StartsWith/Contains)
                    default:
                        if (key.StartsWith("NET.", StringComparison.Ordinal))
                        {
                            if (_manualSensorCache.TryGetValue(key, out var sNet))
                            {
                                result = sNet.Value;
                            }
                            
                            if (result == null && HardwareScanner.Automatic(_cfg.PreferredNetwork))
                            {
                                result = _networkManager.GetBestValue(key, _computer, _cfg, _lastValidMap, _lock);
                            }
                        }
                        else if (key.StartsWith("DISK.", StringComparison.Ordinal))
                        {
                            bool isSpecificDisk = !string.IsNullOrEmpty(_cfg.PreferredDisk);
                            if (useCounter && !isSpecificDisk)
                            {
                                if (key == "DISK.Read") result = _perfManager.GetDiskRead();
                                else if (key == "DISK.Write") result = _perfManager.GetDiskWrite();
                                else if (key == "DISK.Activity") 
                                {
                                    result = _perfManager.GetDiskActive();
                                    if (result.HasValue) result = Math.Clamp(result.Value, 0f, 100f);
                                }
                            }

                            if (result == null && _manualSensorCache.TryGetValue(key, out var sDisk))
                            {
                                result = sDisk.Value;
                            }

                            if (result == null && (!isSpecificDisk || key.EndsWith(".Used", StringComparison.Ordinal)))
                            {
                                result = _diskManager.GetBestValue(key, _computer, _cfg, _lastValidMap, _lock);
                            }
                        }
                        else if (key.Contains("Clock") || key.Contains("Power"))
                        {
                            if (useCounter && key == "CPU.Clock")
                            {
                                result = _perfManager.GetCpuFreq();
                            }
                            
                            skipGenericFallback = true;
                            if (result == null)
                            {
                                result = _componentProcessor.GetCompositeValue(key, _manualSensorCache, _cfg);
                            }
                        }
                        break;
                }

                // 10. 通用传感器查找 (兜底)
                // ★★★ [优化] 移除锁和 _sensorMap 查找，直接查静态缓存 ★★★
                if (!skipGenericFallback && result == null && _manualSensorCache.TryGetValue(key, out var sGen))
                {
                    var val = sGen.Value;
                    if (val.HasValue && float.IsFinite(val.Value))
                    { 
                        _lastValidMap[key] = val.Value; 
                        result = val.Value; 
                    }
                    else if (_lastValidMap.TryGetValue(key, out var last))
                    {
                        return last; // 回退值只供显示，不参与校准。
                    }
                }

                // ★★★ [新增 4] 写入缓存并返回 ★★★
                if (result.HasValue)
                {
                    if (HardwareCalibration.Supports(key)) FreshReadings[key] = result.Value;
                    _tickCache[key] = result.Value;
                    return result.Value;
                }

                return null;
            }
        }

        private static float? ReadMoboTemperature(ISensor sensor) =>
            sensor.Value is > 0 and <= 125 ? sensor.Value : null;

        internal bool TryReadNvidia(NvidiaMetrics.Requests requested)
        {
            if (!_nvidia.TryRead(_computer, _tickCache, requested, _sensorMap.CachedGpu, _cfg)) return false;
            if (requested.Clock) FreshReadings["GPU.Clock"] = _tickCache["GPU.Clock"];
            if (requested.Fan && _tickCache.TryGetValue("GPU.Fan", out var rpm)) FreshReadings["GPU.Fan"] = rpm;
            if (requested.Power) FreshReadings["GPU.Power"] = _tickCache["GPU.Power"];
            return true;
        }

        public void Dispose() { lock (_lock) _nvidia.Dispose(); }
    }
}
