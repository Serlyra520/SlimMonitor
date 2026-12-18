using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.InteropServices; // ★★★ 新增：引用用于内存修剪的库
using System.Reflection; // ★★★ 新增：用于反射关闭历史记录
using LibreHardwareMonitor.Hardware;
using SlimMonitor.src.Core;
using System.Linq;
using System.Threading;

namespace SlimMonitor.src.SystemServices
{
    public sealed class HardwareMonitor : IDisposable
    {
        #region Singleton & Events
        public static HardwareMonitor? Instance { get; private set; }
        #endregion

        #region Private Fields
        private readonly Settings _cfg;
        private readonly Computer _computer;
        private readonly object _lock = new object();

        // 拆分出的子服务
        private readonly SensorMap _sensorMap;
        private readonly NetworkManager _networkManager;
        private readonly DiskManager _diskManager;
        private readonly FpsCounter _fpsCounter;
        private readonly ExtendedMonitor _extended = new();
        private sealed class Sources
        {
            internal readonly ExtraMetric[] Counters;
            internal readonly ExtraMetric[] Frames;
            internal readonly bool Fps, BasicGpu;
            internal readonly Dictionary<string, Dictionary<(string, string), string>> Sensors;

            internal Sources(Settings settings)
            {
                var enabled = settings.MonitorItems.Where(m => m.Source != null &&
                    (settings.OnPanel(m) || (settings.ShowTaskbar && m.VisibleInTaskbar))).ToList();
                Sensors = enabled.Where(m => m.Source!.IsSensor).GroupBy(m => m.Source!.Root)
                    .ToDictionary(g => g.Key, g => g.DistinctBy(m => (m.Source!.Target, m.Source.Sensor))
                        .ToDictionary(m => (m.Source!.Target, m.Source.Sensor), m => m.Key));
                var others = enabled.Select(m => m.Source!).Where(m => !m.IsSensor);
                Frames = others.Where(m => m.Kind is "Low1" or "Low01" or "FrameTime").ToArray();
                BasicGpu = NvidiaMetrics.Supports(settings);
                Fps = Frames.Length != 0 || settings.IsAnyEnabled("FPS");
                Counters = others.Where(m => m.Kind is not ("Low1" or "Low01" or "FrameTime")).ToArray();
            }
        }

        private volatile Sources _sources;
        private volatile Dictionary<string, float> _sensors = new();
        private volatile bool _disposed;

        public IReadOnlyList<ExtraMetric> DiscoverSensors()
        {
            lock (_lock)
            {
                if (_disposed) return [];
                var result = new List<ExtraMetric>();
                foreach (var hw in _computer.Hardware)
                {
                    try { UpdateWithSubHardware(hw); }
                    catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
                    result.AddRange(ExtraMetric.Sensors(hw));
                }
                return result;
            }
        }

        private readonly HardwareValueProvider _valueProvider;

        // 性能计数器管理器
        private readonly PerformanceCounterManager _perfCounterManager;

        private readonly Dictionary<string, float> _lastValidMap = new();
        
        // 状态标记 (防止并发重载)
        private volatile bool _isReloading = false;
        private volatile bool _isOpening = true;
        private bool _gpuMapRepairAttempted = false;
        private volatile bool _cpuTemperatureAvailable = true;
        internal bool CpuTemperatureMissing => !_isOpening && !_cpuTemperatureAvailable && _cfg.IsAnyEnabled("CPU.Temp");

        // 计时器相关
        private long _lastTrafficTime = Environment.TickCount64;
        private long _nextTrafficSave = Environment.TickCount64 + 5000;
        private long _nextSlowScan;
        private long _nextDiskScan;
        #endregion

        #region Public Properties
        // [新增] 允许 UI 层访问原始硬件树（用于硬件信息面板）
        public IComputer ComputerInstance => _computer;
        public object SyncLock => _lock;
        internal Dictionary<string, float> FreshReadings => _valueProvider.FreshReadings;
        #endregion

        #region Constructor
        public HardwareMonitor(Settings cfg)
        {
            _cfg = cfg;
            _sources = new Sources(cfg);
            Instance = this;

            // 1. 初始化 Computer
            _computer = new Computer()
            {
                // ★★★ 修正：强制开启 CPU ★★★
                // 必须始终为 true。如果依赖 IsAnyEnabled("")，当用户未开启任何 CPU 监控项时，
                // LHM 将不会初始化 CPU 节点。后续即使通过热切换开启了风扇监控，
                // 由于 RefreshHardwareConfig 仅切换 IsControllerEnabled 而不更新 IsCpuEnabled，
                // 依然无法读取到依赖 CPU 节点的传感器数据。
                IsCpuEnabled = true, 
                
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsNetworkEnabled = true,
                IsStorageEnabled = true,
                IsMotherboardEnabled = true,
                
                // ★★★ 优化 T0：动态开启控制器扫描 ★★★
                // 默认关闭以避免 USB 冲突，仅当需要风扇/水泵时开启
                IsControllerEnabled = ShouldEnableController(), 

                // 开启电池监控
                IsBatteryEnabled = true,

                IsPsuEnabled = _cfg.ScanPowerDevices,
                IsPowerMonitorEnabled = _cfg.ScanPowerDevices
            };

            // ★★★ [新增] 1. 初始化计数器管理器 (必须在 ValueProvider 之前) ★★★
            _perfCounterManager = new PerformanceCounterManager();

            // 2. 初始化服务
            _sensorMap = new SensorMap();
            _networkManager = new NetworkManager(_perfCounterManager);
            _diskManager = new DiskManager();
            _fpsCounter = new FpsCounter();

            // ★★★ [修改] 2. 将 Manager 注入给 ValueProvider ★★★
            _valueProvider = new HardwareValueProvider(
                _computer, 
                cfg, 
                _sensorMap, 
                _networkManager, 
                _diskManager, 
                _fpsCounter, 
                _perfCounterManager, 
                _lock, 
                _lastValidMap
            );

            // 3. 异步启动 (唯一优化：不卡UI)
            InitializeAsync();
        }
        #endregion

        #region Public Methods

        public float? Get(string key)
        {
            if (_disposed) return null;
            if (key.StartsWith("EXT.", StringComparison.Ordinal))
            {
                if (_sensors.TryGetValue(key, out float raw)) return raw;
                return _extended.Get(key);
            }
            if (_isOpening) return _valueProvider.GetStartupValue(key);
            var reading = _valueProvider.GetValue(key);
            if (key == "CPU.Temp") _cpuTemperatureAvailable = reading is > 0;
            return reading;
        }

        public string GetNetworkIP() => _networkManager.GetCurrentIP();

        // ★★★ [新增] 动态刷新硬件配置 (热切换) ★★★
        public void RefreshHardwareConfig()
        {
            if (_disposed) return;
            _sources = new Sources(_cfg);
            if (_computer.IsControllerEnabled != ShouldEnableController() ||
                _computer.IsPsuEnabled != _cfg.ScanPowerDevices ||
                _computer.IsPowerMonitorEnabled != _cfg.ScanPowerDevices)
                Task.Run(ReloadComputerSafe);
        }

        public void UpdateAll()
        {
            if (_disposed) return;
            FreshReadings.Clear();
            _perfCounterManager.Update(_cfg);
            var sources = _sources;
            _fpsCounter.Update(sources.Fps, sources.Frames.Length != 0);
            _extended.Refresh(sources.Counters);
            if (_isOpening) return;
            var readings = sources.Sensors.Count == 0 && sources.Frames.Length == 0 ? null : new Dictionary<string, float>();
            if (sources.Frames.Length > 0 && _fpsCounter.CurrentFrames() is { } frames)
                foreach (var metric in sources.Frames)
                    if (frames.Read(metric.Kind) is float stat) readings![metric.Key] = stat;

            // [Fix #290] 标记是否需要触发重载（因硬件变更或故障）
            bool needsReload = false;

            try
            {
                // 1. 更新计时器
                double timeDelta = UpdateTiming();

                // 2. 计算更新需求
                var requirements = CheckUpdateRequirements();

                _valueProvider.OnUpdateTickStarted();

                lock (_lock)
                {
                    // 每十分钟兜底重建后，同步取值缓存，避免继续使用旧传感器对象。
                    if (_disposed) return;
                    if (_sensorMap.EnsureFresh(_computer, _cfg))
                        _valueProvider.PreCacheAllSensors(_sensorMap);

                    long now = Environment.TickCount64;
                    bool isSlowScanTick = now >= _nextSlowScan;
                    bool checkAlerts = _cfg.AlertTempEnabled && isSlowScanTick;
                    bool needDiskBgScan = now >= _nextDiskScan;
                    if (isSlowScanTick) _nextSlowScan = now + 3000;
                    if (needDiskBgScan) _nextDiskScan = now + 10000;
                    bool repairGpuMapAfterLoop = false;

                    foreach (var hw in _computer.Hardware)
                    {
                        if (sources.Sensors.Count > 0 && sources.Sensors.TryGetValue(hw.Identifier.ToString(), out var wanted))
                        {
                            try
                            {
                                UpdateWithSubHardware(hw);
                                ReadSensors(hw, wanted, readings!);
                                if (hw.HardwareType == HardwareType.Network && requirements.NeedNet)
                                    _networkManager.ProcessUpdate(hw, _cfg, timeDelta, isSlowScanTick, alreadyUpdated: true);
                                if (HardwareScanner.IsGpuHardware(hw) && ShouldRepairGpuSensorMap()) repairGpuMapAfterLoop = true;
                            }
                            catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
                            continue;
                        }
                        if (hw.HardwareType == HardwareType.Cpu)
                        {
                            if (requirements.NeedCpu || ShouldProbeTemperature(_cfg.IsAnyEnabled("CPU.Temp"),
                                    _cfg.AlertTempEnabled, _cpuTemperatureAvailable, isSlowScanTick))
                                hw.Update();
                            continue;
                        }
                        
                        // [Fix #290] 显卡防闪退保护：双显卡切换时 Update 可能抛出异常
                        if (HardwareScanner.IsGpuHardware(hw) && (requirements.NeedGpu || checkAlerts))
                        { 
                            if (!ShouldUpdateGpuHardware(hw)) continue;
                            if (hw.HardwareType == HardwareType.GpuNvidia && sources.BasicGpu &&
                                _valueProvider.TryReadNvidia()) continue;

                            try
                            {
                                hw.Update();
                                if (ShouldRepairGpuSensorMap()) repairGpuMapAfterLoop = true;
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"[GPU Error] Update failed: {ex.Message}");
                                needsReload = true;
                            }
                            continue; 
                        }

                        if (hw.HardwareType == HardwareType.Memory && requirements.NeedMem) { hw.Update(); continue; }
                        if (hw.HardwareType == HardwareType.Battery && requirements.NeedBat) { hw.Update(); continue; }

                        if (hw.HardwareType == HardwareType.Network && requirements.NeedNet)
                        {
                            _networkManager.ProcessUpdate(hw, _cfg, timeDelta, isSlowScanTick);
                            continue;
                        }
                        if (hw.HardwareType == HardwareType.Storage && (requirements.NeedDisk || checkAlerts))
                        {
                            _diskManager.ProcessUpdate(hw, _cfg, isSlowScanTick, needDiskBgScan);
                            continue;
                        }
                        
                        // 递归更新主板 (Motherboard / SuperIO)
                        if (IsMoboOrCooler(hw) && (requirements.NeedMobo || checkAlerts))
                        {
                             // ★★★ [优化] 降低更新频率：主板传感器每 3 秒更新一次，减少 I/O 阻塞 ★★★
                             if (isSlowScanTick)
                             {
                                 UpdateWithSubHardware(hw);
                             }
                             continue;
                        }
                    }

                    if (repairGpuMapAfterLoop)
                    {
                        RepairGpuSensorMap();
                    }
                }
                
                
                if (readings != null) _sensors = readings;
                else if (_sensors.Count > 0) _sensors = new();
            }
            catch { }

            // [Fix #290] 硬件故障自动恢复
            // 如果检测到 GPU 丢失或驱动崩溃，触发安全重载以刷新硬件列表
            if (needsReload && !_isReloading)
            {
                _isReloading = true;
                System.Diagnostics.Debug.WriteLine("[HardwareMonitor] Hardware change detected, triggering reload...");
                
                // 异步延迟重载，给硬件切换留出缓冲时间
                Task.Run(async () => 
                {
                    try
                    {
                        await Task.Delay(2000); // 等待 2秒让系统硬件列表稳定
                        ReloadComputerSafe();
                    }
                    finally
                    {
                        _isReloading = false;
                    }
                });
            }
        }

        internal static void ReadSelected(IHardware root, IEnumerable<ExtraMetric> selected, Dictionary<string, float> readings)
        {
            ReadSensors(root, selected.ToDictionary(m => (m.Target, m.Sensor), m => m.Key), readings);
        }

        private static void ReadSensors(IHardware root, Dictionary<(string, string), string> wanted, Dictionary<string, float> readings)
        {
            foreach (var (_, sensor) in ExtraMetric.Enumerate(root))
                if (wanted.TryGetValue((sensor.Identifier.ToString(), sensor.Name), out var key) &&
                    sensor.Value is float value && float.IsFinite(value)) readings[key] = value;
        }

        public void Dispose()
        {
            _disposed = true;
            _extended.Dispose();
            // ★★★ 核心修复：加锁！防止与正在运行的 UpdateAll() 冲突 ★★★
            lock (_lock)
            {
                try 
                {
                    // 将 Close 操作放入锁内，确保此时 UpdateAll 不在运行
                    _computer.Close(); 
                }
                catch (Exception ex)
                {
                    // 吞掉关闭时的异常，防止弹窗报错困扰用户
                    System.Diagnostics.Debug.WriteLine($"Dispose Error: {ex.Message}");
                }
            }

            _valueProvider.Dispose();
            _perfCounterManager.Dispose();
            _fpsCounter.Dispose();
            _networkManager.Dispose();
            _diskManager.ClearCache();
            if (Instance == this) Instance = null;
        }
        #endregion

        #region Private Helpers (Logic)

        private void InitializeAsync()
        {
            Task.Run(() =>
            {
                try
                {
                    lock (_lock)
                    {
                        // LHM 打开双 Nvidia 显卡时可能很慢。启动阶段 Get() 已改走性能计数器兜底，
                        // 这里继续加锁只会让设置页等硬件树稳定，不会拖住 CPU/MEM/DISK 首屏数据。
                        if (_disposed) return;
                        _computer.Open();
                        WarmUpMotherboardSensors();
                        WarmUpBatterySensors();

                        // 预热已启用的 GPU 传感器。
                        _sensorMap.Rebuild(_computer, _cfg);
                        
                        // ★★★ [新增] 静态化预热：将所有传感器对象存入 Provider 缓存 ★★★
                        _valueProvider.PreCacheAllSensors(_sensorMap);
                    }

                    _isOpening = false;

                    // 首轮缓存就绪后再做历史记录禁用和内存整理，避免延后第一屏数据。
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(3000);

                        lock (_lock)
                        {
                            if (!_disposed) DisableSensorHistory();
                        }

                    });
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Init Error: {ex.Message}");
                }
                finally
                {
                    _isOpening = false;
                }
            });
        }

        // ★★★ [新增] 动态判断是否需要开启控制器 ★★★
        private bool ShouldEnableController()
        {
            // 检查是否开启了任何需要读取外部控制器的监控项。
            // 主板温度走 Motherboard/SuperIO 硬件树，不应该因此打开 Controller 扫描。
            if (_cfg.ScanControllers || _cfg.IsAnyEnabled("CPU.Fan")) return true;
            if (_cfg.IsAnyEnabled("CPU.Pump")) return true;
            if (_cfg.IsAnyEnabled("CASE.Fan")) return true;
            return false;
        }

        private void WarmUpMotherboardSensors()
        {
            // 主板硬件树本来就是常开。启动时预热一次，保证主板温度即使暂未显示，
            // 也能在 SensorMap.Rebuild 阶段完成有效映射，后续打开显示项可直接读缓存。
            foreach (var hw in _computer.Hardware)
            {
                if (IsMotherboardSensorHardware(hw))
                {
                    try { UpdateWithSubHardware(hw); }
                    catch { }
                }
            }
        }

        private void WarmUpBatterySensors()
        {
            // 电池传感器在新版硬件库中可能需要先 Update 才会稳定暴露数值。
            // 只预热 Battery，避免恢复启动时全硬件 Update 带来的多显卡/磁盘卡顿。
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType == HardwareType.Battery)
                {
                    try { hw.Update(); }
                    catch { }
                }
            }
        }

        private double UpdateTiming()
        {
            long now = Environment.TickCount64;
            double seconds = (now - _lastTrafficTime) / 1000d;
            _lastTrafficTime = now;
            if (now >= _nextTrafficSave)
            {
                _nextTrafficSave = now + 60000;
                TrafficLogger.Save();
            }
            return seconds > 5 ? 0 : seconds;
        }

        internal static bool ShouldProbeTemperature(bool visible, bool alert, bool available, bool slowScan)
            => (visible && available) || (slowScan && (visible || alert));

        private (bool NeedCpu, bool NeedGpu, bool NeedMem, bool NeedNet, bool NeedDisk, bool NeedBat, bool NeedMobo) CheckUpdateRequirements()
        {
            bool useCounter = _cfg.UseWinPerCounters && _perfCounterManager.IsInitialized;
            bool needDisk = _cfg.IsAnyEnabled("DISK.Temp") ||
                (_cfg.IsAnyEnabled("DISK") && (!useCounter || !_perfCounterManager.DiskReady || !string.IsNullOrEmpty(_cfg.PreferredDisk)));
            bool needMobo = _cfg.IsAnyEnabled("MOBO") || ShouldEnableController();

            // 负载和频率优先使用同帧 PDH 结果。无温度读数时由慢速扫描探测恢复。
            bool needCpu = _cfg.IsAnyEnabled("CPU.Voltage") || _cfg.IsAnyEnabled("CPU.Power") ||
                (_cfg.IsAnyEnabled("CPU.Load") && (!useCounter || !_perfCounterManager.GetCpuLoad().HasValue)) ||
                (_cfg.IsAnyEnabled("CPU.Clock") && (!useCounter || !_perfCounterManager.GetCpuFreq().HasValue));
            return (needCpu, _cfg.IsAnyEnabled("GPU"),
                (!useCounter || !_perfCounterManager.MemoryReady) && _cfg.IsAnyEnabled("MEM"), _cfg.IsAnyEnabled("NET") || _cfg.IsAnyEnabled("DATA"),
                needDisk, _cfg.IsAnyEnabled("BAT"), needMobo);
        }

        private void ReloadComputerSafe()
        {
            try
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    // 1. 清理业务缓存
                    _networkManager.ClearCache();
                    _diskManager.ClearCache();
                    _sensorMap.Clear();
                    _gpuMapRepairAttempted = false;
                    _cpuTemperatureAvailable = true;
                    
                    _valueProvider.ClearCache();
                    
                    // 清理扫描器缓存
                    HardwareScanner.ClearCache();

                    // 2. 清理字符串池
                    UIUtils.ClearStringPool();

                    // 3. 关闭旧硬件服务
                    _computer.Close();
                    _computer.IsControllerEnabled = ShouldEnableController();
                    _computer.IsPsuEnabled = _cfg.ScanPowerDevices;
                    _computer.IsPowerMonitorEnabled = _cfg.ScanPowerDevices;

                    _computer.Open();
                    WarmUpMotherboardSensors();
                    WarmUpBatterySensors();

                    DisableSensorHistory();

                    // 建图包含显卡更新，必须与正常采集、硬件关闭保持在同一把锁内。
                    _sensorMap.Rebuild(_computer, _cfg);
                    _valueProvider.PreCacheAllSensors(_sensorMap);
                }

            }
            catch { }
        }

        // =========================================================
        // ★★★ 核心修复：禁用所有传感器的历史记录 ★★★
        // 这将阻止 LibreHardwareMonitor 在内存中保留 24 小时的数据缓存
        // =========================================================
        private void DisableSensorHistory()
        {
            try { _computer.Accept(new DisableHistoryVisitor()); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MemoryFix] Failed: {ex.Message}"); }
        }

        // 递归更新子硬件，确保 SuperIO 刷新
        private void UpdateWithSubHardware(IHardware hw)
        {
            hw.Update();
            foreach (var sub in hw.SubHardware) UpdateWithSubHardware(sub);
        }

        private bool ShouldUpdateGpuHardware(IHardware hw)
        {
            var activeGpu = _sensorMap.CachedGpu;
            if (activeGpu == null) return true;

            // 用户手动选择首选显卡时，严格只刷新该显卡，避免改变既有行为。
            if (_sensorMap.HasExplicitGpuSelection)
            {
                return ReferenceEquals(hw, activeGpu);
            }

            // 自动模式下，除默认显卡外，也刷新实际承载 GPU.* 指标的硬件。
            return ReferenceEquals(hw, activeGpu) || _sensorMap.IsMappedGpuSensorHardware(hw);
        }

        private bool ShouldRepairGpuSensorMap()
        {
            if (_gpuMapRepairAttempted || !_cfg.IsAnyEnabled("GPU")) return false;

            if (IsEnabledGpuSensorMissing("GPU.Load")) return true;
            if (IsEnabledGpuSensorMissing("GPU.Temp")) return true;
            if (IsEnabledGpuSensorMissing("GPU.Fan")) return true;

            if (_cfg.IsAnyEnabled("GPU.VRAM") &&
                !HasMappedSensor("GPU.VRAM.Used") &&
                !HasMappedSensor("GPU.VRAM.Total") &&
                !HasMappedSensor("GPU.VRAM.Load"))
            {
                return true;
            }

            return false;
        }

        private bool IsEnabledGpuSensorMissing(string key)
        {
            return _cfg.IsAnyEnabled(key) && !HasMappedSensor(key);
        }

        private bool HasMappedSensor(string key)
        {
            return _sensorMap.TryGetSensor(key, out var sensor) && sensor != null;
        }

        private void RepairGpuSensorMap()
        {
            if (_gpuMapRepairAttempted) return;

            _gpuMapRepairAttempted = true;
            _sensorMap.Rebuild(_computer, _cfg);
            _valueProvider.PreCacheAllSensors(_sensorMap);
        }

        private static bool IsMoboOrCooler(IHardware hw)
        {
            return hw.HardwareType == HardwareType.Motherboard || 
                   hw.HardwareType == HardwareType.SuperIO || 
                   hw.HardwareType == HardwareType.Cooler;
        }

        private static bool IsMotherboardSensorHardware(IHardware hw)
        {
            return hw.HardwareType == HardwareType.Motherboard ||
                   hw.HardwareType == HardwareType.SuperIO;
        }
        #endregion

        #region Inner Visitors
        // ★★★ 核心修复：禁用所有传感器的历史记录 ★★★
        /// <summary>
        /// 专用访问器：将所有 Sensor 的 ValuesTimeWindow 设为 0
        /// </summary>
        private class DisableHistoryVisitor : IVisitor
        {
            public void VisitComputer(IComputer computer) => computer.Traverse(this);
            public void VisitHardware(IHardware hardware)
            {
                foreach (var sub in hardware.SubHardware) sub.Accept(this);
                foreach (var sensor in hardware.Sensors) VisitSensor(sensor);
            }
            public void VisitSensor(ISensor sensor)
            {
                // ★ 关键：通过反射设置 ValuesTimeWindow = TimeSpan.Zero
                // 因为 ISensor 接口通常不暴露这个属性，它属于具体的 Sensor 类
                try
                {
                    var prop = sensor.GetType().GetProperty("ValuesTimeWindow");
                    if (prop != null && prop.CanWrite) prop.SetValue(sensor, TimeSpan.Zero);
                }
                catch { }
            }
            public void VisitParameter(IParameter parameter) { }
        }

        #endregion
    }
}
