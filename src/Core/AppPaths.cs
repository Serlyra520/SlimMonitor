namespace SlimMonitor.src.Core;

internal static class AppPaths
{
    internal static readonly bool Installed =
        AppContext.TryGetSwitch("SlimMonitor.Installed", out var installed) && installed;

    public static string Data { get; } = Installed
        ? InstalledData(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
        : AppContext.BaseDirectory;

    // 每个 Windows 账户首次启动时独立迁移。重复升级或重置设置不再读取旧数据。
    internal static string InstalledData(string local)
    {
        string target = Path.Combine(local, "SlimMonitor");
        if (Directory.Exists(target)) return target;
        string legacy = Path.Combine(local, "LiteMonitor");
        if (!Directory.Exists(legacy)) return Directory.CreateDirectory(target).FullName;

        string staging = Directory.CreateDirectory(Path.Combine(local, $"SlimMonitor-{Guid.NewGuid():N}.tmp")).FullName;
        try
        {
            foreach (string name in new[] { "settings.json", "TrafficHistory.json", "HardwareHistory.json" })
            {
                Copy(name);
                Copy(name + ".bak");
            }
            string themes = Path.Combine("resources", "themes");
            string source = Path.Combine(legacy, themes);
            if (Directory.Exists(source))
            {
                Directory.CreateDirectory(Path.Combine(staging, themes));
                foreach (var file in Directory.EnumerateFiles(source, "*.json"))
                    Copy(Path.Combine(themes, Path.GetFileName(file)));
            }
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
        return target;

        void Copy(string name)
        {
            string path = Path.Combine(legacy, name);
            if (File.Exists(path)) File.Copy(path, Path.Combine(staging, name));
        }
    }

    private static readonly Lazy<string> ThemeFolder = new(() =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(Data, "resources", "themes")).FullName;
        if (Installed)
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "resources", "themes");
            if (!Directory.Exists(bundled)) return folder;
            foreach (string source in Directory.EnumerateFiles(bundled, "*.json"))
            {
                string target = Path.Combine(folder, Path.GetFileName(source));
                try { if (!File.Exists(target)) File.Copy(source, target); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
        }
        return folder;
    });

    internal static string Themes => ThemeFolder.Value;
}
