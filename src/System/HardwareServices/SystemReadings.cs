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
        double pageGB = m.PageSize / 1073741824d;
        totalGB = (float)(m.Total * pageGB);
        usedGB = (float)((m.Total - m.Available) * pageGB);
        return totalGB > 0;
    }

    public static void Memory(Dictionary<string, double> values)
    {
        if (!GetPerformanceInfo(out var m, Marshal.SizeOf<PerformanceInfo>())) return;
        values["Available"] = (double)m.Available * m.PageSize;
        values["Commit"] = (double)m.Commit * m.PageSize;
        values["Limit"] = (double)m.Limit * m.PageSize;
        if (m.Limit > 0) values["CommitLoad"] = 100d * m.Commit / m.Limit;
    }

    private static IEnumerable<ManagementBaseObject> Query(string scope, string query)
    {
        using var search = new ManagementObjectSearcher(scope, query);
        search.Options.Timeout = TimeSpan.FromSeconds(3);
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

    public static Dictionary<string, double> Slow(bool page, bool battery, bool disks, CancellationToken token = default)
    {
        var result = new Dictionary<string, double>();
        if (page) TryRead(() =>
        {
            double used = 0, size = 0;
            foreach (var file in Query(@"root\cimv2", "SELECT CurrentUsage,AllocatedBaseSize FROM Win32_PageFileUsage"))
            {
                used += Convert.ToDouble(file["CurrentUsage"]);
                size += Convert.ToDouble(file["AllocatedBaseSize"]);
            }
            result["PageUsed"] = used * 1048576f;
            result["PageSize"] = size * 1048576f;
        });
        token.ThrowIfCancellationRequested();
        if (disks) TryRead(() =>
        {
            foreach (var disk in Query(@"root\Microsoft\Windows\Storage", "SELECT UniqueId,HealthStatus FROM MSFT_PhysicalDisk"))
                if (disk["HealthStatus"] != null && disk["UniqueId"] is string id)
                    result["Health/" + id] = Convert.ToSingle(disk["HealthStatus"]);
        });
        token.ThrowIfCancellationRequested();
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

    internal static uint? Capacity(object? value) => value switch
    {
        uint u when u < uint.MaxValue => u, ushort n => n, int i when i >= 0 => (uint)i,
        ulong l when l < uint.MaxValue => (uint)l, long l when l is >= 0 and < uint.MaxValue => (uint)l,
        _ => null
    };

    private static Dictionary<string, uint> BatteryInfo(string cls, string field)
    {
        var rows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        TryRead(() =>
        {
            foreach (var row in Query(@"root\wmi", $"SELECT InstanceName,{field} FROM {cls}"))
                if (row["InstanceName"] is string id && Capacity(row[field]) is uint v)
                    rows[id] = v;
        });
        return rows;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[] table, ref uint bytes, bool sorted,
        int family, int tableClass, uint reserved);

    // TCP_TABLE_OWNER_PID_ALL 的 IPv4 行长 24，IPv6 行长 56，只有 dwState 参与计数。
    internal static int Established(ReadOnlySpan<byte> table, bool ipv6)
    {
        const uint established = 5;
        int size = ipv6 ? 56 : 24, offset = ipv6 ? 48 : 0;
        if (table.Length < 4) return 0;
        int rows = Math.Min((table.Length - 4) / size, BitConverter.ToInt32(table));
        int count = 0;
        for (int i = 0; i < rows; i++)
            if (BitConverter.ToUInt32(table.Slice(4 + i * size + offset)) == established) count++;
        return count;
    }

    public static float Connections()
    {
        int count = 0;
        foreach (int family in new[] { 2, 23 })
        {
            if (family == 23 && !System.Net.Sockets.Socket.OSSupportsIPv6) continue;
            uint bytes = 16384;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var data = System.Buffers.ArrayPool<byte>.Shared.Rent(checked((int)bytes));
                try
                {
                    bytes = (uint)data.Length;
                    uint status = GetExtendedTcpTable(data, ref bytes, false, family, 5, 0);
                    if (status == 122 && attempt < 2) continue;
                    if (status != 0) return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
                        .Count(c => c.State == TcpState.Established);
                    count += Established(data, family == 23);
                    break;
                }
                finally { System.Buffers.ArrayPool<byte>.Shared.Return(data); }
            }
        }
        return count;
    }
}
