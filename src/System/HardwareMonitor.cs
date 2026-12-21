using System;
using System.Collections.Generic;
using System.Threading.Tasks;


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
            internal readonly bool Fps;
            internal readonly NvidiaMetrics.Requests Gpu;
            internal readonly HashSet<string> Keys = new(StringComparer.OrdinalIgnoreCase);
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
                Gpu = new NvidiaMetrics.Requests(settings);
                foreach (var item in settings.MonitorItems)
                {
                    if (item.Source != null || !settings.OnPanel(item) && !(settings.ShowTaskbar && item.VisibleInTaskbar)) continue;
                    Keys.Add(item.Key);
                    int separator = item.Key.IndexOf('.');
                    if (separator > 0) Keys.Add(item.Key[..separator]);
                }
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
        private int _reloadPending;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly object _sampleGate = new();
        private long _reloadAfter;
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

        public double? Get(string key)
        {
            lock (_sampleGate) return Read(key);
        }

        private double? Read(string key)
        {
            if (_disposed) return null;
            if (key.StartsWith("EXT.", StringComparison.Ordinal))
            {
                if (_sensors.TryGetValue(key, out float raw)) return raw;
                return _extended.Get(key);
            }
            if (key == "DATA.DayUp") return TrafficLogger.GetTodayStats().up;
            if (key == "DATA.DayDown") return TrafficLogger.GetTodayStats().down;
            if (_isOpening) return _valueProvider.GetStartupValue(key);
            var reading = _valueProvider.GetValue(key);
            if (key == "CPU.Temp") _cpuTemperatureAvailable = reading is > 0;
            return reading;
        }

        public string GetNetworkIP()
        {
            System.Net.NetworkInformation.NetworkInterface? adapter;
            lock (_lock)
            {
                if (_disposed) return "";
                adapter = _networkManager.CurrentAdapter(_cfg.PreferredNetwork);
            }
            return NetworkManager.Address(adapter);
        }

        // ★★★ [新增] 动态刷新硬件配置 (热切换) ★★★
        public void RefreshHardwareConfig()
        {
            if (_disposed) return;
            _sources = new Sources(_cfg);
            if (_computer.IsControllerEnabled != ShouldEnableController() ||
                _computer.IsPsuEnabled != _cfg.ScanPowerDevices ||
                _computer.IsPowerMonitorEnabled != _cfg.ScanPowerDevices)
                RequestReload(150);
        }

        public void UpdateAll()
        {
            lock (_sampleGate) UpdateCore();
        }

        private void UpdateCore()
        {
            if (_disposed) return;
            if (_reloadAfter != 0 && Environment.TickCount64 >= _reloadAfter) RequestReload(0);
            FreshReadings.Clear();
            _perfCounterManager.Update(_cfg);
            var sources = _sources;
            _fpsCounter.Update(sources.Fps, sources.Frames.Length != 0);
            _extended.Refresh(sources.Counters);
            if (_isOpening) return;
            var readings = _sensors;
            readings.Clear();
            if (sources.Frames.Length > 0 && _fpsCounter.CurrentFrames() is { } frames)
                foreach (var metric in sources.Frames)
                    if (frames.Read(metric.Kind) is float stat) readings[metric.Key] = stat;

            // [Fix #290] 标记是否需要触发重载（因硬件变更或故障）
            bool needsReload = false;

            try
            {
                // 1. 更新计时器
                double timeDelta = UpdateTiming();

                // 2. 计算更新需求
                var requirements = CheckUpdateRequirements(sources.Keys);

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
                                if (hw.HardwareType == HardwareType.Storage)
                                    _diskManager.ProcessUpdate(hw, _cfg, isSlowScanTick, needDiskBgScan, selectedSensor: true);
                                else UpdateWithSubHardware(hw);
                                ReadSensors(hw, wanted, readings);
                                if (hw.HardwareType == HardwareType.Network && requirements.NeedNet)
                                    _networkManager.ProcessUpdate(hw, _cfg, timeDelta, isSlowScanTick, alreadyUpdated: true);
                                if (HardwareScanner.IsGpuHardware(hw) && ShouldRepairGpuSensorMap()) repairGpuMapAfterLoop = true;
                            }
                            catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
                            continue;
                        }
                        if (hw.HardwareType == HardwareType.Cpu)
                        {
                            if (requirements.NeedCpu || ShouldProbeTemperature(sources.Keys.Contains("CPU.Temp"),
                                    _cfg.AlertTempEnabled, _cpuTemperatureAvailable, isSlowScanTick))
                                hw.Update();
                            continue;
                        }
                        
                        // [Fix #290] 显卡防闪退保护：双显卡切换时 Update 可能抛出异常
                        if (HardwareScanner.IsGpuHardware(hw) && (requirements.NeedGpu || checkAlerts))
                        { 
                            if (!ShouldUpdateGpuHardware(hw)) continue;
                            if (hw.HardwareType == HardwareType.GpuNvidia && hw == _sensorMap.CachedGpu &&
                                _valueProvider.TryReadNvidia(sources.Gpu)) continue;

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
                
                
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            if (needsReload) RequestReload(2000);
        }

        private void RequestReload(int delay)
        {
            if (_disposed || Interlocked.Exchange(ref _reloadPending, 1) != 0) return;
            var token = _lifetime.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, token);
                    token.ThrowIfCancellationRequested();
                    ReloadComputerSafe();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                finally { Interlocked.Exchange(ref _reloadPending, 0); }
            });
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
            lock (_sampleGate)
            {
                if (_disposed) return;
                _disposed = true;
                _lifetime.Cancel();
                lock (_lock)
                {
                    _valueProvider.Dispose();
                    _perfCounterManager.Dispose();
                    _networkManager.Dispose();
                    _diskManager.ClearCache();
                    try { _computer.Close(); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                }
                _extended.Dispose();
                _fpsCounter.Dispose();
                if (Instance == this) Instance = null;
            }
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
                        DisableSensorHistory();

                        // 预热已启用的 GPU 传感器。
                        _sensorMap.Rebuild(_computer, _cfg);
                        
                        // ★★★ [新增] 静态化预热：将所有传感器对象存入 Provider 缓存 ★★★
                        _valueProvider.PreCacheAllSensors(_sensorMap);
                    }

                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex);
                    _reloadAfter = Environment.TickCount64 + 10000;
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
                TrafficLogger.SaveInBackground();
            }
            return seconds > 5 ? 0 : seconds;
        }

        internal static bool ShouldProbeTemperature(bool visible, bool alert, bool available, bool slowScan)
            => (visible && available) || (slowScan && (visible || alert));

        private (bool NeedCpu, bool NeedGpu, bool NeedMem, bool NeedNet, bool NeedDisk, bool NeedBat, bool NeedMobo) CheckUpdateRequirements(HashSet<string> keys)
        {
            bool useCounter = _cfg.UseWinPerCounters && _perfCounterManager.IsInitialized;
            bool needDisk = keys.Contains("DISK.Temp") ||
                (keys.Contains("DISK") && (!useCounter || !_perfCounterManager.DiskReady || !string.IsNullOrEmpty(_cfg.PreferredDisk)));
            bool needMobo = keys.Contains("MOBO") || ShouldEnableController();

            // 负载和频率优先使用同帧 PDH 结果。无温度读数时由慢速扫描探测恢复。
            bool needCpu = keys.Contains("CPU.Voltage") || keys.Contains("CPU.Power") ||
                (keys.Contains("CPU.Load") && (!useCounter || !_perfCounterManager.GetCpuLoad().HasValue)) ||
                (keys.Contains("CPU.Clock") && (!useCounter || !_perfCounterManager.GetCpuFreq().HasValue));
            return (needCpu, keys.Contains("GPU"),
                (!_cfg.UseWinPerCounters || !_perfCounterManager.MemoryReady) && keys.Contains("MEM"), keys.Contains("NET") || keys.Contains("DATA"),
                needDisk, keys.Contains("BAT"), needMobo);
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


                    // 2. 清理字符串池
                    Settings.DetectedGpuVramTotalGB = 0;
                    _lastValidMap.Clear();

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
                    _reloadAfter = 0;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                _reloadAfter = Environment.TickCount64 + 10000;
            }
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
            private readonly Dictionary<Type, System.Reflection.PropertyInfo?> _windows = new();
            public void VisitSensor(ISensor sensor)
            {
                // ★ 关键：通过反射设置 ValuesTimeWindow = TimeSpan.Zero
                // 因为 ISensor 接口通常不暴露这个属性，它属于具体的 Sensor 类
                try
                {
                    var type = sensor.GetType();
                    if (!_windows.TryGetValue(type, out var prop))
                        _windows[type] = prop = type.GetProperty("ValuesTimeWindow");
                    if (prop != null && prop.CanWrite) prop.SetValue(sensor, TimeSpan.Zero);
                }
                catch { }
            }
            public void VisitParameter(IParameter parameter) { }
        }

        #endregion
    }
}
