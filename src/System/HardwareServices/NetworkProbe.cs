using System.Net;
using System.Net.NetworkInformation;

namespace SlimMonitor.src.SystemServices;

internal sealed class NetworkProbe
{
    private readonly Queue<bool> _window = new();
    private long _next;
    private Task<long?>? _pending;
    public float? Latency { get; private set; }
    public float? Loss => _window.Count == 0 ? null : 100f * _window.Count(failed => failed) / _window.Count;

    internal void Record(long? milliseconds)
    {
        Latency = milliseconds;
        if (_window.Count == 30) _window.Dequeue();
        _window.Enqueue(milliseconds == null);
    }

    public void Update(string target)
    {
        if (_pending?.IsCompleted == true)
        {
            Record(_pending.GetAwaiter().GetResult());
            _pending = null;
        }
        long now = Environment.TickCount64;
        if (_pending != null || now < _next || !IPAddress.TryParse(target, out var ip)) return;
        _next = now + 2000;
        _pending = Measure(ip);
    }

    private static async Task<long?> Measure(IPAddress address)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, 1500).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (Exception e) when (e is PingException or InvalidOperationException or ArgumentException) { return null; }
    }
}
