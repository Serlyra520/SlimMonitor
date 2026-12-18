using System.Management;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;

namespace SlimMonitor.src.SystemServices;

internal static class SystemReadings
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInfo
    {
        public uint Size;
        public nuint Commit, Limit, Peak, Total, Available, Cache, Kernel, Paged, NonPaged, PageSize;
        public uint Handles, Processes, Threads;
    }

    [DllImport("psapi.dll")]
    private static extern bool GetPerformanceInfo(out PerformanceInfo info, int size);

    internal static bool PhysicalMemory(out float totalGB, out float usedGB)
    {
        totalGB = usedGB = 0;
        if (!GetPerformanceInfo(out var m, Marshal.SizeOf<PerformanceInfo>()) || m.Total == 0 || m.Available > m.Total) return false;
        float pageGB = m.PageSize / 1073741824f;
        totalGB = m.Total * pageGB;
        usedGB = (m.Total - m.Available) * pageGB;
        return totalGB > 0;
    }

    public static void Memory(Dictionary<string, float> values)
    {
        if (!GetPerformanceInfo(out var m, Marshal.SizeOf<PerformanceInfo>())) return;
        values["Available"] = (float)m.Available * m.PageSize;
        values["Commit"] = (float)m.Commit * m.PageSize;
        values["Limit"] = (float)m.Limit * m.PageSize;
        if (m.Limit > 0) values["CommitLoad"] = 100f * m.Commit / m.Limit;
    }

    private static IEnumerable<ManagementBaseObject> Query(string scope, string query)
    {
        using var search = new ManagementObjectSearcher(scope, query);
        using var rows = search.Get();
        foreach (ManagementBaseObject row in rows)
            using (row) yield return row;
    }

    private static void TryRead(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException)
        {
            System.Diagnostics.Debug.WriteLine(e.Message);
        }
    }

    public static Dictionary<string, string> Disks()
    {
        var result = new Dictionary<string, string>();
        TryRead(() =>
        {
            foreach (var disk in Query(@"root\Microsoft\Windows\Storage", "SELECT UniqueId,FriendlyName,DeviceId FROM MSFT_PhysicalDisk"))
            {
                if (disk["UniqueId"] is string id && id.Length > 0)
                    result[id] = $"{disk["FriendlyName"]} #{disk["DeviceId"]}";
            }
        });
        return result;
    }

    public static Dictionary<string, float> Slow(bool page, bool battery, bool disks)
    {
        var result = new Dictionary<string, float>();
        if (page) TryRead(() =>
        {
            float used = 0, size = 0;
            foreach (var file in Query(@"root\cimv2", "SELECT CurrentUsage,AllocatedBaseSize FROM Win32_PageFileUsage"))
            {
                used += Convert.ToSingle(file["CurrentUsage"]);
                size += Convert.ToSingle(file["AllocatedBaseSize"]);
            }
            result["PageUsed"] = used * 1048576f;
            result["PageSize"] = size * 1048576f;
        });
        if (disks) TryRead(() =>
        {
            foreach (var disk in Query(@"root\Microsoft\Windows\Storage", "SELECT UniqueId,HealthStatus FROM MSFT_PhysicalDisk"))
                if (disk["HealthStatus"] != null && disk["UniqueId"] is string id)
                    result["Health/" + id] = Convert.ToSingle(disk["HealthStatus"]);
        });
        if (battery)
        {
            var design = BatteryInfo("BatteryStaticData", "DesignedCapacity");
            var full = BatteryInfo("BatteryFullChargedCapacity", "FullChargedCapacity");
            var cycles = BatteryInfo("BatteryCycleCount", "CycleCount");
            double original = 0, actual = 0;
            foreach (var (id, capacity) in design)
                if (capacity > 0 && full.TryGetValue(id, out var charged) && charged > 0)
                {
                    original += capacity;
                    actual += charged;
                }
            if (original > 0) result["BatteryHealth"] = (float)(100 * actual / original);
            if (cycles.Count > 0) result["Cycles"] = cycles.Values.Max();
            var status = SystemInformation.PowerStatus;
            if (status.PowerLineStatus == PowerLineStatus.Offline && status.BatteryLifeRemaining >= 0)
                result["Runtime"] = status.BatteryLifeRemaining / 60f;
        }
        return result;
    }

    private static Dictionary<string, uint> BatteryInfo(string cls, string field)
    {
        var rows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        TryRead(() =>
        {
            foreach (var row in Query(@"root\wmi", $"SELECT InstanceName,{field} FROM {cls}"))
                if (row["InstanceName"] is string id && row[field] is uint v && v != uint.MaxValue)
                    rows[id] = v;
        });
        return rows;
    }

    public static float Connections() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
        .Count(c => c.State == TcpState.Established);
}
