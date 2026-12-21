using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.Core;


namespace SlimMonitor.SystemServices
{
    public class NetworkManager : IDisposable
    {
        // ★★★ [修复] 状态隔离：每个硬件拥有独立的网络状态，不再全局共享 ★★★
        private class NetworkState
        {
            public NetworkInterface? NativeAdapter;
            public long LastNativeUpload;
            public long LastNativeDownload;
            public long LastMatchAttempt = -10000;
            public int Missing;
            
            // 缓存 LHM 传感器
            public ISensor? CachedUpSensor;
            public ISensor? CachedDownSensor;
        }
        private readonly Dictionary<IHardware, NetworkState> _netStates = new();
        
        // 网络智能缓存
        private IHardware? _cachedNetHw;
        private long _lastNetScan;
        private readonly long _startTime = Environment.TickCount64; // 启动时间
        private volatile bool _shouldResetAdapters = false; // [Fix #287] 网络变更标记

        // ★★★ 依赖注入：性能计数器 (用于获取 SMB 流量) ★★★
        private readonly PerformanceCounterManager _perfManager;

        public NetworkManager(PerformanceCounterManager perfManager)
        {
            _perfManager = perfManager;
            NetworkChange.NetworkAddressChanged += AddressChanged;
        }

        private void AddressChanged(object? sender, EventArgs e)
        {
            _singleAdapter = false;
            _nextAdapterCheck = 0;
            _shouldResetAdapters = true;
        }

        public void Dispose()
        {
            NetworkChange.NetworkAddressChanged -= AddressChanged;
            ClearCache();
        }

        public void ClearCache()
        {
            _netStates.Clear();
            _cachedNetHw = null;
            InfoService.InfoService.Instance.InvalidateIP();
        }

        // ===========================================================
        // 更新逻辑 (原 UpdateAll 中的部分)
        // ===========================================================
        public void ProcessUpdate(IHardware hw, Settings cfg, double timeDelta, bool isSlowScanTick, bool alreadyUpdated = false)
        {
            // 适配器切换由采样线程处理，关闭 IP 看板后仍能重新绑定网卡。
            if (_shouldResetAdapters)
            {
                _shouldResetAdapters = false;
                foreach (var state in _netStates.Values)
                {
                    state.NativeAdapter = null;
                    state.LastMatchAttempt = -10000;
                }
            }
            bool isTarget = HardwareScanner.Automatic(cfg.PreferredNetwork)
                ? (_cachedNetHw != null ? hw == _cachedNetHw : HardwareScanner.Matches(hw, cfg.LastAutoNetwork))
                : HardwareScanner.Matches(hw, cfg.PreferredNetwork);
            bool isStartupPhase = Environment.TickCount64 - _startTime < 3000;

            if (isTarget)
            {
                if (!alreadyUpdated) hw.Update();
                AccumulateTraffic(hw, cfg, timeDelta);
            }
            else if (isStartupPhase || IsVirtualNetwork(hw.Name))
            {
                return;
            }
            else if (isSlowScanTick)
            {
                if (!alreadyUpdated) hw.Update();
            }
        }

        // [新增] 获取当前 IP (带 10秒 缓存)
        // 由硬件锁保护获取适配器引用。系统 IP 查询在锁外执行。
        internal NetworkInterface? CurrentAdapter(string preference)
        {
            if (!HardwareScanner.Automatic(preference))
                return _netStates.FirstOrDefault(p => HardwareScanner.Matches(p.Key, preference)).Value?.NativeAdapter;
            return _cachedNetHw != null && _netStates.TryGetValue(_cachedNetHw, out var state) ? state.NativeAdapter : null;
        }

        internal static string Address(NetworkInterface? selected)
        {
            var candidates = selected == null ? NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => !IsVirtualNetwork(n.Description) && !IsVirtualNetwork(n.Name)).OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0).AsEnumerable() : [selected];
            string? fallback = null;
            string? preferredV4 = null;
            int score = -1;
            foreach (var nic in candidates)
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var item in nic.GetIPProperties().UnicastAddresses)
                {
                    var ip = item.Address;
                    if (System.Net.IPAddress.IsLoopback(ip)) continue;
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var bytes = ip.GetAddressBytes();
                        if (bytes[0] == 169 && bytes[1] == 254) continue;
                        int rank = nic.GetIPProperties().GatewayAddresses.Count > 0 ? 4 : 0;
                        if (nic.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet) rank += 2;
                        if (bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                            bytes[0] == 192 && bytes[1] == 168) rank++;
                        if (rank > score) { score = rank; preferredV4 = ip.ToString(); }
                    }
                    if (ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.IsIPv6LinkLocal) fallback ??= ip.ToString();
                }
            }
            return preferredV4 ?? fallback ?? "";
        }

        internal static string? Direction(string name)
        {
            if (HasWord(name, _upKW)) return "NET.Up";
            return HasWord(name, _downKW) ? "NET.Down" : null;

            static bool HasWord(string name, string[] terms)
            {
                foreach (string term in terms)
                {
                    int i = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                    int end = i + term.Length;
                    if (i >= 0 && (i == 0 || !char.IsLetter(name[i - 1])) &&
                        (end == name.Length || !char.IsLetter(name[end]))) return true;
                }
                return false;
            }
        }

        public float? GetBestValue(string key, Computer computer, Settings cfg, Dictionary<string, float> lastValidMap, object syncLock)
        {
            // 2. 自动选优 (带缓存) - 原 GetBestNetworkValue
            // A. 尝试运行时缓存
            if (_cachedNetHw != null)
            {
                // ★★★ 【修复 1】存活检查：如果缓存的硬件对象已经不在当前的硬件列表中（已失效），强制丢弃 ★★★
                if (!computer.Hardware.Contains(_cachedNetHw))
                {
                    _cachedNetHw = null;
                }
                else
                {
                    float? cachedVal = ReadNetworkSensor(_cachedNetHw, key, lastValidMap, syncLock);
                    // 逻辑优化：如果有流量，直接用；如果没流量但距离上次全盘扫描 < 3秒，也直接用。
                    if ((cachedVal.HasValue && cachedVal.Value > 0.1f) ||
                        Environment.TickCount64 - _lastNetScan < 3000)
                    {
                        return cachedVal;
                    }
                }
            }

            // ★★★ [漏掉的部分] B. 尝试启动时缓存 (Settings 中的记录) ★★★
            if (_cachedNetHw == null && !string.IsNullOrEmpty(cfg.LastAutoNetwork))
            {
                // 尝试直接找上次记住的网卡
                var savedHw = HardwareScanner.Find(computer, cfg.LastAutoNetwork, h => h.HardwareType == HardwareType.Network);
                if (savedHw != null)
                {
                    // 找到了！直接设为缓存，跳过全盘扫描
                    _cachedNetHw = savedHw;
                    _lastNetScan = Environment.TickCount64;
                    return ReadNetworkSensor(savedHw, key, lastValidMap, syncLock);
                }
            }

            // C. 全盘扫描
            IHardware? bestHw = null;
            double bestScore = double.MinValue;
            ISensor? bestTarget = null;

            foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Network))
            {
                double penalty = IsVirtualNetwork(hw.Name) ? -1e9 : 0;
                ISensor? up = null, down = null;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Throughput) continue;
                    if (Direction(s.Name) == "NET.Up") up ??= s;
                    if (Direction(s.Name) == "NET.Down") down ??= s;
                }
                if (up == null && down == null) continue;
                double score = (up?.Value ?? 0) + (down?.Value ?? 0) + penalty;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestHw = hw;
                    bestTarget = (key == "NET.Up") ? up : down;
                }
            }

            // D. 更新缓存
            if (bestHw != null)
            {
                _cachedNetHw = bestHw;
                _lastNetScan = Environment.TickCount64;
                
                // ★★★ [漏掉的部分] 记住这次的选择 ★★★
                if (cfg.LastAutoNetwork != HardwareScanner.Id(bestHw))
                {
                    cfg.LastAutoNetwork = HardwareScanner.Id(bestHw);
                    cfg.AutoDeviceChanged = true;
                    InfoService.InfoService.Instance.InvalidateIP();
                }
            }

            // E. 返回
            if (bestTarget?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }

        private float? ReadNetworkSensor(IHardware hw, string key, Dictionary<string, float> lastValidMap, object syncLock)
        {
            ISensor? target = null;
            foreach (var s in hw.Sensors)
            {
                if (s.SensorType != SensorType.Throughput) continue;
                if (key == "NET.Up" && Direction(s.Name) == "NET.Up") { target = s; break; }
                if (key == "NET.Down" && Direction(s.Name) == "NET.Down") { target = s; break; }
            }

            if (target?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }

        // ===========================================================
        // 流量累积与匹配 (原 HardwareMonitor.cs 核心逻辑)
        // ===========================================================
        private void AccumulateTraffic(IHardware hw, Settings cfg, double seconds)
        {
            // 1. 获取或创建当前硬件的独立状态
            if (!_netStates.TryGetValue(hw, out var state))
            {
                state = new NetworkState();
                _netStates[hw] = state;
            }

            long finalUp = 0;
            long finalDown = 0;

            // A. LHM 估算值
            if (state.CachedUpSensor == null || state.CachedDownSensor == null)
            {
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Throughput) continue;
                    if (Direction(s.Name) == "NET.Up") state.CachedUpSensor ??= s;
                    if (Direction(s.Name) == "NET.Down") state.CachedDownSensor ??= s;
                }
            }
            long lhmUpDelta = (long)((state.CachedUpSensor?.Value ?? 0) * seconds);
            long lhmDownDelta = (long)((state.CachedDownSensor?.Value ?? 0) * seconds);

            // B. 原生精准值
            MatchNativeNetworkAdapter(hw.Name, state);
            
            bool nativeValid = false;
            long nativeUpDelta = 0;
            long nativeDownDelta = 0;

            if (state.NativeAdapter != null)
            {
                try
                {
                    var stats = state.NativeAdapter.GetIPStatistics();
                    long currUp = stats.BytesSent;
                    long currDown = stats.BytesReceived;

                    if (currUp >= state.LastNativeUpload) nativeUpDelta = currUp - state.LastNativeUpload;
                    if (currDown >= state.LastNativeDownload) nativeDownDelta = currDown - state.LastNativeDownload;

                    state.LastNativeUpload = currUp;
                    state.LastNativeDownload = currDown;
                    nativeValid = true;
                }
                catch (Exception ex) { state.NativeAdapter = null; DiagnosticsLog.Write("Network.Adapter", ex); }
            }

            // C. 决策时刻
            if (nativeValid)
            {
                if ((nativeUpDelta + nativeDownDelta == 0) && (lhmUpDelta + lhmDownDelta > 51200))
                {
                    // 匹配错误
                    finalUp = lhmUpDelta;
                    finalDown = lhmDownDelta;
                    if (++state.Missing >= 3) state.NativeAdapter = null;
                }
                else
                {
                    state.Missing = 0;
                    finalUp = nativeUpDelta;
                    finalDown = nativeDownDelta;
                }
            }
            else
            {
                finalUp = lhmUpDelta;
                finalDown = lhmDownDelta;
            }

            // ★★★ [新增] 忽略内网流量 (SMB) ★★★
            // 如果用户开启了此选项，且计数器已就绪，则从总流量中扣除 SMB 流量
            if (cfg.IgnoreSmbTraffic && Environment.TickCount64 >= _nextAdapterCheck)
            {
                _nextAdapterCheck = Environment.TickCount64 + 5000;
                try
                {
                    var active = NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                        n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).Take(2).ToArray();
                    _singleAdapter = active.Length == 1 && active[0].Id == state.NativeAdapter?.Id;
                }
                catch (NetworkInformationException ex) { _singleAdapter = false; DiagnosticsLog.Write("Network.Count", ex); }
            }
            if (cfg.IgnoreSmbTraffic && _singleAdapter)
            {
                if (_perfManager.IsInitialized)
                {
                    // 获取估算的 SMB 流量 (内部已包含 1.2 倍的协议开销补偿)
                    var smb = _perfManager.GetEstimatedSmbBytes(seconds);
                    
                    if (smb.UpBytes > 0 || smb.DownBytes > 0)
                    {
                        // 扣除 (由于采样时间误差，防止扣成负数)
                        if (smb.UpBytes > 0) finalUp = Math.Max(0, finalUp - smb.UpBytes);
                        if (smb.DownBytes > 0) finalDown = Math.Max(0, finalDown - smb.DownBytes);
                    }
                }
                else
                {
                    // Debug.WriteLine("[SMB_DEBUG] IgnoreSmbTraffic=True but PerfManager NOT Initialized!");
                }
            }

            // D. 存入数据
            // ★★★ [新增] 安全阀：单次增量超过 10GB 视为异常丢弃 ★★★
            if (finalUp > 10737418240L || finalDown > 10737418240L) return;

            if (finalUp > 0 || finalDown > 0)
            {
                cfg.SessionUploadBytes += finalUp;
                cfg.SessionDownloadBytes += finalDown;
                TrafficLogger.AddTraffic(finalUp, finalDown);
            }
        }

        private volatile bool _singleAdapter;
        private long _nextAdapterCheck;

        private void MatchNativeNetworkAdapter(string lhmName, NetworkState state)
        {
            if (state.NativeAdapter != null) return;
            if (Environment.TickCount64 - state.LastMatchAttempt < 10000) return;
            state.LastMatchAttempt = Environment.TickCount64;

            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                
                var exact = nics.FirstOrDefault(n => n.Name.Equals(lhmName, StringComparison.OrdinalIgnoreCase))
                    ?? nics.FirstOrDefault(n => n.Description.Equals(lhmName, StringComparison.OrdinalIgnoreCase));
                if (exact != null) { SetNativeAdapter(exact, state); return; }
                if (lhmName.Length <= 5) return;
                var tokens = lhmName.Split(_tokenSeparators, StringSplitOptions.RemoveEmptyEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var nic in nics)
                {
                    int matches = nic.Description.Split(_tokenSeparators, StringSplitOptions.RemoveEmptyEntries)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Count(tokens.Contains);
                    if (matches > 2 && matches > tokens.Count * .6) { SetNativeAdapter(nic, state); return; }
                }
            }
            catch (Exception ex) { state.NativeAdapter = null; DiagnosticsLog.Write("Network.Adapter", ex); }
        }
        private static readonly char[] _tokenSeparators = { ' ', '(', ')', '[', ']', '-', '_', '#' };
        // 优化的SplitTokens方法，使用预分配的列表减少内存分配
        private void SetNativeAdapter(NetworkInterface nic, NetworkState state)
        {
            state.NativeAdapter = nic;
            try
            {
                var stats = nic.GetIPStatistics();
                state.LastNativeUpload = stats.BytesSent;
                state.LastNativeDownload = stats.BytesReceived;
            }
            catch (Exception ex) { state.NativeAdapter = null; DiagnosticsLog.Write("Network.Adapter", ex); }
        }

        private static bool IsVirtualNetwork(string name)
        {
            foreach (var k in _virtualNicKW)
            {
                if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static readonly string[] _upKW = { "upload", "uploaded", "up", "sent", "send", "tx", "transmit" };
        private static readonly string[] _downKW = { "download", "downloaded", "down", "received", "receive", "rx" };
        private static readonly string[] _virtualNicKW = { "virtual", "vmware", "hyper-v", "hyper v", "vbox", "host-only", "host only", "vpn", "loopback", "tunnel", "tap", "tun", "bluetooth", "zerotier", "tailscale", "wan miniport", "vethernet", "docker", "wsl", "wireguard", "npcap" };
    }
}