using System.Net;
using SlimMonitor;
using SlimMonitor.Core;
using SlimMonitor.Core.Actions;
using SlimMonitor.SystemServices;

internal static class ReleaseTests
{
    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    private sealed class Response(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.RequestUri?.AbsoluteUri == "https://api.github.com/repos/Serlyra520/SlimMonitor/releases/latest" &&
                request.Method == HttpMethod.Get && request.Headers.UserAgent.Count == 1, "own release endpoint");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    internal static async Task Run(bool live)
    {
        Check(Version.TryParse(ReleaseUpdates.Current, out _) && ReleaseUpdates.IsNewer("v0.10", "0.9"), "version and numeric ordering");
        Check(!ReleaseUpdates.IsNewer("v0.1.0", "0.1") && !ReleaseUpdates.IsNewer("V0.0", "0.1") &&
            !ReleaseUpdates.IsNewer("v0.2-beta", "0.1"), "same, older, prerelease");
        Check(ReleaseUpdates.IsNewer("v1.0", "0.2") && !ReleaseUpdates.IsNewer("v1.0", "1.0.0.0"),
            "stable upgrade from 0.2");
        var initial = SettingsHelper.CreateInitial();
        Check(initial.LogEnabled && initial.LogMinutes == 60 && initial.LogSizeMB == 10 && initial.LogIntervalSeconds == 1 &&
              initial.ClickThrough && initial.SmartStyle && !initial.HideTrayIcon && initial.Thresholds.DataDownMB.Crit == 5096,
            "initial overlay and session log");
        Check(!initial.AutoStart && initial.OverlayHotkey == (Keys.Control | Keys.F1) && initial.ScreenDevice == "" &&
              initial.LastAutoDisk == "" && initial.LastAutoNetwork == "" && initial.Position == new Point(-1, -1) &&
              initial.LatestRelease == "" && initial.LastUpdateCheckUtc == default, "manual startup, default shortcut and independent device discovery");
        var now = DateTime.UtcNow;
        Check(ReleaseUpdates.UntilNext(now.AddDays(-1), now) == TimeSpan.Zero &&
              ReleaseUpdates.UntilNext(now.AddHours(-1), now) == TimeSpan.FromHours(23), "daily checks");
        var cfg = new Settings();
        var draft = cfg.DeepClone();
        async Task<string?> Fetch(Response? response = null)
        {
            var result = await ReleaseUpdates.CheckAsync(default, response);
            if (result.Tag != null) ReleaseUpdates.Remember(cfg, result.Tag);
            return result.Tag;
        }
        Check(await Fetch(new Response("""{"draft":false,"prerelease":false,"tag_name":"v999.2"}""")) == "v999.2", "published update");
        SettingsChanger.Merge(cfg, draft);
        Check(ReleaseUpdates.Available(cfg) == "v999.2" && cfg.LastUpdateCheckUtc >= now, "cached update survives settings");
        Check(await Fetch(new Response("""{"draft":true,"prerelease":false,"tag_name":"v1.0"}""")) == null &&
              await Fetch(new Response("""{"draft":false,"prerelease":true,"tag_name":"v1.0"}""")) == null &&
              await Fetch(new Response("{")) == null &&
              await Fetch(new Response("{}", HttpStatusCode.Forbidden)) == null &&
              cfg.LatestRelease == "v999.2", "ignore drafts, previews and failed checks");
        if (live)
        {
            var release = await Fetch();
            Check(release == "v" + ReleaseUpdates.Current && ReleaseUpdates.Available(cfg) == null, "live release is current");
        }

        var root = Directory.CreateTempSubdirectory("SlimMonitor-migration-");
        try
        {
            string legacy = Path.Combine(root.FullName, "LiteMonitor");
            Directory.CreateDirectory(Path.Combine(legacy, "resources", "themes"));
            string[] saved = ["settings.json", "settings.json.bak", "HardwareHistory.json", "TrafficHistory.json", "resources/themes/自定义.json"];
            foreach (var file in saved) File.WriteAllText(Path.Combine(legacy, file), file);
            File.WriteAllText(Path.Combine(legacy, "other.txt"), "unrelated");
            string target = AppPaths.InstalledData(root.FullName);
            Check(saved.All(file => File.ReadAllText(Path.Combine(target, file)) == file &&
                File.Exists(Path.Combine(legacy, file))) && !File.Exists(Path.Combine(target, "other.txt")), "copy only personal data, keep originals");
            File.WriteAllText(Path.Combine(target, "settings.json"), "new");
            Check(AppPaths.InstalledData(root.FullName) == target && File.ReadAllText(Path.Combine(target, "settings.json")) == "new", "never overwrite new settings");
            Check(!AppPaths.Installed && AppPaths.Data == AppContext.BaseDirectory, "portable isolation");
        }
        finally { root.Delete(true); }
    }
}
