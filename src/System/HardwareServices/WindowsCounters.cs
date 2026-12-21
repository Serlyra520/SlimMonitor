using System.Runtime.InteropServices;

namespace SlimMonitor.SystemServices;

// PDH 英文路径可在不同语言的 Windows 上使用。速率类计数器首轮只建立基准。
internal sealed class WindowsCounters(string path) : IDisposable
{
    private IntPtr _query, _counter;
    private long _retry;
    private IntPtr _buffer;
    private uint _capacity;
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
            if (PdhCollectQueryData(_query) != 0) Backoff();
            return null;
        }
        if (PdhCollectQueryData(_query) != 0) { Backoff(); return null; }
        uint bytes = 0;
        uint status = PdhGetFormattedCounterArray(_counter, DoubleFormat, ref bytes, out _, IntPtr.Zero);
        if (status != MoreData || bytes == 0)
        {
            if (status != 0) Backoff();
            return null;
        }
        if (bytes > _capacity)
        {
            _buffer = Marshal.ReAllocHGlobal(_buffer, checked((nint)bytes));
            _capacity = bytes;
        }
        var buffer = _buffer;
        status = PdhGetFormattedCounterArray(_counter, DoubleFormat, ref bytes, out uint count, buffer);
        if (status != 0)
        {
            if (status != MoreData) Backoff();
            return null;
        }
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            var row = Marshal.PtrToStructure<CounterRow>(buffer + i * Marshal.SizeOf<CounterRow>());
            if (row.Status <= 1 && Marshal.PtrToStringUni(row.Name) is string name && double.IsFinite(row.Value))
                result[name] = row.Value;
        }
        return result;

    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterRow { public IntPtr Name; public uint Status; public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhOpenQuery(string? source, nuint data, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhAddEnglishCounter(IntPtr query, string path, nuint data, out IntPtr counter);
    [DllImport("pdh.dll")] internal static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] internal static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] internal static extern uint PdhCloseQuery(IntPtr query);

    private void Backoff()
    {
        Dispose();
        _retry = Environment.TickCount64 + 30000;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
        _capacity = 0;
        _query = _counter = _buffer = IntPtr.Zero;
    }
}
