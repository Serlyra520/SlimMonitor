using System.Runtime.InteropServices;

namespace SlimMonitor.src.SystemServices;

// PDH 英文路径可在不同语言的 Windows 上使用。速率类计数器首轮只建立基准。
internal sealed class WindowsCounters(string path) : IDisposable
{
    private IntPtr _query, _counter;
    private long _retry;
    private const uint MoreData = 0x800007D2, DoubleFormat = 0x200;

    public Dictionary<string, double>? Read()
    {
        if (_query == IntPtr.Zero)
        {
            if (Environment.TickCount64 < _retry) return null;
            if (PdhOpenQuery(null, 0, out _query) != 0 ||
                PdhAddEnglishCounter(_query, path, 0, out _counter) != 0)
            {
                Dispose();
                _retry = Environment.TickCount64 + 30000;
                return null;
            }
            PdhCollectQueryData(_query);
            return null;
        }
        if (PdhCollectQueryData(_query) != 0) return null;
        uint bytes = 0;
        if (PdhGetFormattedCounterArray(_counter, DoubleFormat, ref bytes, out _, IntPtr.Zero) != MoreData)
            return null;
        var buffer = Marshal.AllocHGlobal(checked((int)bytes));
        try
        {
            if (PdhGetFormattedCounterArray(_counter, DoubleFormat, ref bytes, out uint count, buffer) != 0)
                return null;
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<CounterRow>(buffer + i * Marshal.SizeOf<CounterRow>());
                if (row.Status <= 1 && Marshal.PtrToStringUni(row.Name) is string name && double.IsFinite(row.Value))
                    result[name] = row.Value;
            }
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterRow { public IntPtr Name; public uint Status; public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhOpenQuery(string? source, nuint data, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhAddEnglishCounter(IntPtr query, string path, nuint data, out IntPtr counter);
    [DllImport("pdh.dll")] internal static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] internal static extern uint PdhCloseQuery(IntPtr query);

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _counter = IntPtr.Zero;
    }
}
