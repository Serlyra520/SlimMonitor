using System.Diagnostics;
using System.IO.Hashing;
using System.Text;
using SlimMonitor.src.Core;

namespace SlimMonitor;

internal static class Program
{
    internal static bool RestartRequested { get; set; }

    internal static string MutexName(string directory)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        return $@"Global\SlimMonitor_{XxHash3.HashToUInt64(Encoding.UTF8.GetBytes(path)):X16}";
    }

    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(false, MutexName(AppContext.BaseDirectory));
        try { if (!mutex.WaitOne(0)) return; }
        catch (AbandonedMutexException) { /* WaitOne 已取得所有权。 */ }

        try
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => DiagnosticsLog.Write("UI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception error) DiagnosticsLog.Write("Background", error);
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                DiagnosticsLog.Write("Task", e.Exception);
                e.SetObserved();
            };
            using var main = new MainForm();
            using var context = new ApplicationContext();
            main.FormClosed += (_, _) => context.ExitThread();
            if (Settings.Load().HideMainForm) main.StartHidden();
            else main.Show();
            Application.Run(context);
        }
        finally { mutex.ReleaseMutex(); }

        if (RestartRequested && Environment.ProcessPath is string exe)
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
    }
}
