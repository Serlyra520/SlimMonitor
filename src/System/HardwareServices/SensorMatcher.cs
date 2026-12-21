using System;
using LibreHardwareMonitor.Hardware;

namespace SlimMonitor.SystemServices
{
    /// <summary>
    /// 传感器匹配器 (原 SensorMap.NormalizeKey)
    /// 职责：负责将花里胡哨的原始传感器名称，识别为标准 Key (如 "CPU.Temp")
    /// 通俗易懂：这是"翻译官"，把硬件术语翻译成软件能懂的通用词
    /// </summary>
    public static class SensorMatcher
    {
        // 复用 HardwareRules 的字符串匹配，避免重复造轮子
        private static bool Has(string source, string sub) => HardwareRules.Has(source, sub);

        /// <summary>
        /// 尝试匹配传感器名称到标准 Key
        /// </summary>
        internal static int Score(string key, ISensor sensor)
        {
            string name = sensor.Name;
            return key switch
            {
                "BAT.Percent" => Has(name, "charge") ? 2 : 1,
                "CPU.Power" or "GPU.Power" => Has(name, "package") ? 3 : Has(name, "board") ? 2 : 1,
                "CPU.Voltage" => Has(name, "vcore") ? 3 : 2,
                "GPU.Temp" => Has(name, "core") ? 3 : Has(name, "hot spot") ? 2 : 1,
                "GPU.VRAM.Used" or "GPU.VRAM.Total" when HardwareRules.ShouldUseSharedMemory(sensor.Hardware)
                    => Has(name, "shared") ? 2 : 1,
                _ => Has(name, "D3D") ? 0 : 1
            };
        }

        public static string? Match(IHardware hw, ISensor s)
        {
            string name = s.Name;
            var type = hw.HardwareType;

            // --- CPU ---
            if (type == HardwareType.Cpu)
            {
                // 新代码：增加 "package" 支持，防止某些 CPU 把总负载叫 "CPU Package"
                if (s.SensorType == SensorType.Load)
                {
                    if (Has(name, "total") || Has(name, "package")) 
                        return "CPU.Load";
                }
                if (s.SensorType == SensorType.Temperature)
                {
                    if (Has(name, "distance") || Has(name, "tjmax") || Has(name, "soc") ||
                        Has(name, "vrm") || Has(name, "fan") || Has(name, "pump") ||
                        Has(name, "liquid") || Has(name, "coolant")) return null;
                    if (Has(name, "package") || Has(name, "average") || Has(name, "tctl") ||
                        Has(name, "tdie") || Has(name, "ccd") || Has(name, "cpu") || Has(name, "core"))
                        return "CPU.Temp";
                }
                if (s.SensorType == SensorType.Power && !Has(name, "soc") && !Has(name, "uncore") &&
                    (Has(name, "package") || name.Equals("CPU Cores", StringComparison.OrdinalIgnoreCase))) return "CPU.Power";
                // [New] CPU Voltage
                if (s.SensorType == SensorType.Voltage && (Has(name, "core") || Has(name, "cpu") || Has(name, "vcore")))
                {
                    // Exclude distractions
                    if (!Has(name, "vid") && !Has(name, "uncore") && !Has(name, "soc") && !Has(name, "gt") && !Has(name, "sa") && !Has(name, "aux"))
                        return "CPU.Voltage";
                }
            }

            // --- GPU ---
            if (type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            {
                if (s.SensorType == SensorType.Clock && (Has(name, "core") || Has(name, "graphics") || Has(name, "shader"))) return "GPU.Clock";
                if (s.SensorType == SensorType.Power && (Has(name, "package") || Has(name, "board") || Has(name, "ppt") || Has(name, "core") || Has(name, "gpu"))) return "GPU.Power";
                if (s.SensorType == SensorType.Load && (Has(name, "core") || Has(name, "d3d 3d"))) return "GPU.Load";
                if (s.SensorType == SensorType.Temperature && !Has(name, "soc") && !Has(name, "vr") && !Has(name, "memory") &&
                    (Has(name, "core") || Has(name, "hot spot") || Has(name, "hotspot") || name.Equals("GPU", StringComparison.OrdinalIgnoreCase))) return "GPU.Temp";
                
                // VRAM Logic (简化且准确)
                // 1. 根据硬件规则判断是否应该优先找共享内存 (核显)
                bool preferShared = HardwareRules.ShouldUseSharedMemory(hw);

                if (s.SensorType == SensorType.SmallData && (Has(name, "memory") || Has(name, "dedicated") || Has(name, "shared")))
                {
                    bool isShared = Has(name, "shared");
                    bool isDedicated = Has(name, "dedicated");
                    // Generic "Memory Used" (Vendor sensors often just say "Memory Used")
                    bool isGenericMem = !isShared && !isDedicated && Has(name, "memory");

                    if (preferShared)
                    {
                        // Integrated: Only accept Shared Memory
                        if (isShared && Has(name, "used")) return "GPU.VRAM.Used";
                        if (isShared && Has(name, "total")) return "GPU.VRAM.Total";
                        
                        // Fallback: 如果没有 Shared Memory (比如某些老驱动)，但有 Generic Memory，勉强用一下
                        // 但必须排除 Dedicated (核显通常没有专用显存，如果有也是假的或者极小)
                        if (isGenericMem && Has(name, "used")) return "GPU.VRAM.Used";
                        if (isGenericMem && Has(name, "total")) return "GPU.VRAM.Total";
                    }
                    else
                    {
                        // Discrete: Accept Dedicated or Generic Memory (Block Shared)
                        if (!isShared) 
                        {
                            if (Has(name, "used")) return "GPU.VRAM.Used";
                            if (Has(name, "total")) return "GPU.VRAM.Total";
                        }
                    }
                }
                
                if (s.SensorType == SensorType.Load && Has(name, "memory")) return "GPU.VRAM.Load";
            }

            // --- Memory ---
            if (type == HardwareType.Memory) 
            {
                // [Critical Fix] 严格排除虚拟内存 (Virtual Memory)
                if (Has(hw.Name, "virtual")) return null;
                
                // 1. 负载
                // ★★★ 增强版匹配：支持名称仅为 "Memory" 的负载传感器 (常见于 LibreHardwareMonitor) ★★★
                if (s.SensorType == SensorType.Load)
                {
                     if (Has(name, "memory")) return "MEM.Load";
                     // 兼容只有 "Load" 字样的传感器
                     if (name.Equals("Load", StringComparison.OrdinalIgnoreCase)) return "MEM.Load";
                }
                
                // 2. ★ 增强版匹配：同时接受 Data 和 SmallData
                if (s.SensorType == SensorType.Data || s.SensorType == SensorType.SmallData)
                {
                    if (Has(name, "used")) return "MEM.Used";
                    // [Fix] 恢复对 Free 的支持，防止部分系统 Available 传感器缺失或命名为 Free
                    if (Has(name, "available") || Has(name, "free")) return "MEM.Available";
                }
            }

            // --- Battery ---
            if (type == HardwareType.Battery)
            {
                if (s.SensorType == SensorType.Level)
                {
                    // Fix: 过滤掉电池损耗/健康度数据 (通常也标记为 Level 类型)
                    if (Has(name, "Degradation") || Has(name, "Wear")) return null;
                    
                    return "BAT.Percent";
                }
                if (s.SensorType == SensorType.Power)
                {
                    // 无论当前是充电还是放电，只要是 Power 类型的电池传感器，都进行映射。
                    return "BAT.Power";
                }
                if (s.SensorType == SensorType.Voltage) return "BAT.Voltage";
                if (s.SensorType == SensorType.Current) return "BAT.Current";
            }

            return null;
        }
    }
}
