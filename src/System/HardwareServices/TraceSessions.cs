using System.Diagnostics;
using Microsoft.Diagnostics.Tracing.Session;
using SlimMonitor.Core;

namespace SlimMonitor.SystemServices;

internal static class TraceSessions
{
    private static readonly Lazy<bool> Sweep = new(Cleanup);
    private static int _notice;
    internal static string? TakeNotice() => Interlocked.Exchange(ref _notice, 0) switch
    {
        1 => "TraceDenied", 2 => "TraceFormat", _ => null
    };

    internal static void ReportFormat() => Interlocked.CompareExchange(ref _notice, 2, 0);

    internal static bool PermissionDenied(Exception ex)
    {
        if (ex is not UnauthorizedAccessException && ex.HResult != unchecked((int)0x80070005) &&
            ex is not System.ComponentModel.Win32Exception { NativeErrorCode: 5 }) return false;
        Interlocked.Exchange(ref _notice, 1);
        return true;
    }

    internal static TraceEventSession Open(string kind)
    {
        _ = Sweep.Value;
        return new TraceEventSession($"SlimMonitor-{kind}-{Environment.ProcessId}-{Guid.NewGuid():N}");
    }

    internal static bool TryOwner(string name, out int pid)
    {
        pid = 0;
        var parts = name.Split('-');
        return parts.Length == 4 && parts[0] == "SlimMonitor" && parts[1] is "FPS" or "Net" &&
            Guid.TryParseExact(parts[3], "N", out _) && int.TryParse(parts[2], out pid) && pid > 0;
    }

    // 只处理进程号已经消失且名称严格匹配的会话。权限不足、PID 已复用或旧格式均跳过。
    private static bool Cleanup()
    {
        try
        {
            foreach (string name in TraceEventSession.GetActiveSessionNames())
            {
                if (!TryOwner(name, out int pid) || pid == Environment.ProcessId) continue;
                try { using var owner = Process.GetProcessById(pid); }
                catch (ArgumentException)
                {
                    using var orphan = TraceEventSession.GetActiveSession(name);
                    orphan?.Stop(true);
                }
            }
            return true;
        }
        catch (Exception ex) { DiagnosticsLog.Write("ETW.Cleanup", ex); return false; }
    }
}
