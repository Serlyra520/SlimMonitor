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

    internal readonly record struct Result(string? Tag, int? Status);
    private static readonly HttpClient Client = CreateClient(new HttpClientHandler { AllowAutoRedirect = false });

    private static HttpClient CreateClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SlimMonitor/" + Current);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    internal static void Remember(Settings cfg, string tag)
    {
        cfg.LatestRelease = tag;
        cfg.LastUpdateCheckUtc = DateTime.UtcNow;
        cfg.Save();
    }

    internal static async Task<Result> CheckAsync(CancellationToken token, HttpMessageHandler? handler = null)
    {
        try
        {
            using var testClient = handler == null ? null : CreateClient(handler);
            using var response = await (testClient ?? Client).GetAsync(Endpoint, token);
            if (!response.IsSuccessStatusCode) return new(null, (int)response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            var root = json.RootElement;
            if (!root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return default;
            string name = tag.GetString()!;
            return Version.TryParse(name.TrimStart('v', 'V'), out _) ? new(name, (int)response.StatusCode) : default;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
            return default;
        }
    }
}
