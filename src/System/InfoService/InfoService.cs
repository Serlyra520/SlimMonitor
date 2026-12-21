using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using SlimMonitor.src.Core;

namespace SlimMonitor.src.SystemServices.InfoService;

public sealed class InfoService
{
    public static InfoService Instance { get; } = new();
    private readonly string _host = Environment.MachineName;
    private volatile string _ip = "";
    private string _time = "", _uptime = "", _language = "";
    private long _second = -1, _minute = -1, _next;
    private int _reading;

    [DllImport("kernel32.dll")]
    private static extern bool QueryUnbiasedInterruptTime(out ulong ticks);

    private InfoService() => NetworkChange.NetworkAddressChanged += (_, _) => InvalidateIP();
    public void InvalidateIP()
    {
        _ip = "";
        Interlocked.Exchange(ref _next, 0);
    }

    public string GetValue(string key) => key switch
    {
        "Time" => _time, "HOST" => _host, "IP" => _ip.Length == 0 ? "—" : _ip,
        "Uptime" => _uptime, _ => ""
    };

    // 时间字符串仅由界面线程更新。使用系统运行计时，不推测 Explorer 的启动时间。
    public void Update()
    {
        var now = DateTime.Now;
        string lang = LanguageManager.CurrentLang;
        long second = now.Ticks / TimeSpan.TicksPerSecond;
        if (_second != second || lang != _language)
        {
            _second = second;
            _time = now.ToString("ddd HH:mm:ss", CultureInfo.GetCultureInfo(lang == "zh" ? "zh-CN" : "en-US"));
            var span = QueryUnbiasedInterruptTime(out var ticks)
                ? TimeSpan.FromTicks((long)ticks) : TimeSpan.FromMilliseconds(Environment.TickCount64);
            long minute = span.Ticks / TimeSpan.TicksPerMinute;
            if (_minute != minute || lang != _language)
            {
                _minute = minute;
                _language = lang;
                _uptime = lang == "zh"
                    ? (span.Days > 0 ? $"{span.Days}天 " : "") + $"{span.Hours}时 {span.Minutes}分"
                    : (span.Days > 0 ? $"{span.Days}d " : "") + $"{span.Hours}h {span.Minutes}m";
            }
        }
        if (Environment.TickCount64 < Interlocked.Read(ref _next) || Interlocked.Exchange(ref _reading, 1) != 0) return;
        Interlocked.Exchange(ref _next, long.MaxValue);
        _ = Task.Run(() =>
        {
            try
            {
                string ip = HardwareMonitor.Instance?.GetNetworkIP() ?? "";
                if (Interlocked.CompareExchange(ref _next, Environment.TickCount64 + (ip.Length > 0 ? 30000 : 2000), long.MaxValue) == long.MaxValue)
                    _ip = ip;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                Interlocked.Exchange(ref _next, Environment.TickCount64 + 2000);
            }
            finally { Volatile.Write(ref _reading, 0); }
        });
    }
}
