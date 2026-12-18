using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.src.Core;

namespace SlimMonitor.src.SystemServices
{
    /// <summary>
    /// 组件处理器：负责 CPU 和 GPU 的复杂数值加工（聚合、修正、过滤）
    /// </summary>
    public class ComponentProcessor
    {
        private readonly IComputer _computer;
        private readonly SensorMap _sensorMap;

        private List<ISensor>? _cpuLoadSensorsCache = null;
        private readonly List<ISensor> _temperatures = new();
        private long _nextTemperatureScan;
        private bool _hadTemperature;

        public ComponentProcessor(IComputer computer, SensorMap sensorMap)
        {
            _computer = computer;
            _sensorMap = sensorMap;
        }

        public void ClearCache()
        {
            _cpuLoadSensorsCache = null;
            _temperatures.Clear();
            _nextTemperatureScan = 0;
            _hadTemperature = false;
        }

        /// <summary>
        /// 获取 CPU 负载 (多核平均)
        /// </summary>
        public float? GetCpuLoad()
        {
            if (_cpuLoadSensorsCache == null)
            {
                var cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
                if (cpu != null)
                {
                    _cpuLoadSensorsCache = new List<ISensor>();
                    foreach (var s in cpu.Sensors)
                    {
                        if (s.SensorType != SensorType.Load) continue;
                        if (SensorMap.Has(s.Name, "Core") && SensorMap.Has(s.Name, "#") && 
                            !SensorMap.Has(s.Name, "Total") && !SensorMap.Has(s.Name, "SOC") && 
                            !SensorMap.Has(s.Name, "Max") && !SensorMap.Has(s.Name, "Average"))
                        {
                            _cpuLoadSensorsCache.Add(s);
                        }
                    }
                }
            }

            if (_cpuLoadSensorsCache != null && _cpuLoadSensorsCache.Count > 0)
            {
                double totalLoad = 0;
                int coreCount = 0;
                foreach (var s in _cpuLoadSensorsCache)
                {
                    if (s.Value.HasValue) { totalLoad += s.Value.Value; coreCount++; }
                }
                if (coreCount > 0) return (float)(totalLoad / coreCount);
            }
            return null;
        }

        // 温度传感器可能在首次成功读取后才出现。缺失期间按慢速采样周期重新枚举。
        public float? GetCpuTemp()
        {
            long now = Environment.TickCount64;
            bool scanned = now >= _nextTemperatureScan;
            if (scanned)
            {
                _temperatures.Clear();
                foreach (var cpu in _computer.Hardware)
                    if (cpu.HardwareType == HardwareType.Cpu)
                        foreach (var sensor in cpu.Sensors)
                            if (sensor.SensorType == SensorType.Temperature && SensorMatcher.Match(cpu, sensor) == "CPU.Temp")
                                _temperatures.Add(sensor);
            }

            float? die = null, maximum = null, average = null;
            foreach (var sensor in _temperatures)
            {
                if (sensor.Value is not float value || value is not (> 0 and <= 125)) continue;
                if (SensorMap.Has(sensor.Name, "Tctl") || (SensorMap.Has(sensor.Name, "Tdie") && !SensorMap.Has(sensor.Name, "CCD")))
                    die = Math.Max(die ?? 0, value);
                else if (SensorMap.Has(sensor.Name, "Average"))
                    average = Math.Max(average ?? 0, value);
                else
                    maximum = Math.Max(maximum ?? 0, value);
            }
            var result = die ?? maximum ?? average;
            if (scanned) _nextTemperatureScan = now + (result.HasValue ? 30000 : 3000);
            if (_hadTemperature && !result.HasValue) _nextTemperatureScan = 0;
            _hadTemperature = result.HasValue;
            return result;
        }

        /// <summary>
        /// 获取复合数值 (频率、功耗等带修正或过滤逻辑的数值)
        /// </summary>
        public float? GetCompositeValue(string key, Dictionary<string, ISensor> sensorCache)
        {
            if (key == "CPU.Clock")
            {
                if (_sensorMap.CpuCoreCache.Count == 0) return null;
                double sum = 0; int count = 0; float maxRaw = 0;
                
                // Zen 5 频率修正逻辑
                float correctionFactor = 1.0f;
                if (_sensorMap.CpuBusSpeedSensor != null && _sensorMap.CpuBusSpeedSensor.Value.HasValue)
                {
                    float bus = _sensorMap.CpuBusSpeedSensor.Value.Value;
                    if (bus > 1.0f && bus < 20.0f) 
                    { 
                        float factor = 100.0f / bus; 
                        if (factor > 2.0f && factor < 10.0f) correctionFactor = factor; 
                    }
                }

                foreach (var core in _sensorMap.CpuCoreCache)
                {
                    if (core.Clock == null || !core.Clock.Value.HasValue) continue;
                    float clk = core.Clock.Value.Value * correctionFactor;
                    if (clk > maxRaw) maxRaw = clk;
                    if (clk > 400f) { sum += clk; count++; }
                }
                if (count > 0) return (float)(sum / count);
                return maxRaw;
            }

            if (key == "CPU.Power")
            {
                if (sensorCache.TryGetValue("CPU.Power", out var s) && s.Value.HasValue) 
                { 
                    // 熔断保护：过滤异常高功耗
                    if (s.Value.Value > 600.0f) return null;
                    return s.Value.Value; 
                }
                return null;
            }

            if (key.StartsWith("GPU"))
            {
                var gpu = _sensorMap.CachedGpu;
                if (gpu == null) return null;
                if (key == "GPU.Clock")
                {
                    var s = gpu.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Clock && (SensorMap.Has(x.Name, "graphics") || SensorMap.Has(x.Name, "core") || SensorMap.Has(x.Name, "shader")));
                    if (s != null && s.Value.HasValue) 
                    { 
                        float val = s.Value.Value; 
                        if (val > 6000.0f) return null; 
                        return val; 
                    }
                }
                else if (key == "GPU.Power")
                {
                    var s = gpu.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Power && (SensorMap.Has(x.Name, "package") || SensorMap.Has(x.Name, "ppt") || SensorMap.Has(x.Name, "board") || SensorMap.Has(x.Name, "core") || SensorMap.Has(x.Name, "gpu")));
                    if (s != null && s.Value.HasValue) 
                    { 
                        float val = s.Value.Value; 
                        if (val > 1200.0f) return null; 
                        return val; 
                    }
                }
            }
            return null;
        }
    }
}
