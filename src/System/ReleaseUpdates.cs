using System.Reflection;
using System.Text.Json;

namespace SlimMonitor.src.SystemServices;

internal static class ReleaseUpdates
{
    public const string Project = "https://github.com/Serlyra520/SlimMonitor";
    public const string Releases = Project + "/releases/latest";
    private const string Endpoint = "https://api.github.com/repos/Serlyra520/SlimMonitor/releases/latest";
    public static readonly string Current = typeof(ReleaseUpdates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal static bool IsNewer(string tag, string current)
    {
        static Version? Parse(string value) =>
            Version.TryParse(value.Trim().TrimStart('v', 'V'), out var v)
                ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0)) : null;

        return Parse(tag) is Version latest && Parse(current) is Version installed && latest > installed;
    }

    internal static string? Available(Settings cfg) =>
        !string.IsNullOrEmpty(cfg.LatestRelease) && IsNewer(cfg.LatestRelease, Current) ? cfg.LatestRelease : null;

    internal static TimeSpan UntilNext(DateTime checkedAt, DateTime now) =>
        checkedAt > now || now - checkedAt >= TimeSpan.FromDays(1)
            ? TimeSpan.Zero : TimeSpan.FromDays(1) - (now - checkedAt);

    // 返回 null 表示请求失败。只取稳定版本号，打开页面时固定使用本仓库地址。
    internal static async Task<string?> CheckAsync(Settings cfg, HttpMessageHandler? handler = null)
    {
        try
        {
            using var client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(10),
                MaxResponseContentBufferSize = 1024 * 1024
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SlimMonitor/" + Current);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.GetAsync(Endpoint);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            var root = json.RootElement;
            if (!root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;
            string name = tag.GetString()!;
            if (!Version.TryParse(name.TrimStart('v', 'V'), out _)) return null;
            cfg.LatestRelease = name;
            cfg.LastUpdateCheckUtc = DateTime.UtcNow;
            cfg.Save();
            return name;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
