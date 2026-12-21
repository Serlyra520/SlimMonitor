using System.Diagnostics;

namespace SlimMonitor.src.Core;

internal static class DiagnosticsLog
{
    private static readonly object Gate = new();

    internal static void Write(string source, Exception error)
    {
        Debug.WriteLine(error);
        try
        {
            lock (Gate)
            {
                string file = Path.Combine(AppPaths.Data, "SlimMonitor_Error.log");
                if (File.Exists(file) && new FileInfo(file).Length > 1048576)
                    File.Move(file, file + ".bak", true);
                File.AppendAllText(file, $"[{DateTimeOffset.Now:O}] {source}\r\n{error}\r\n");
            }
        }
        catch (Exception e) { Debug.WriteLine(e.Message); }
    }
}
