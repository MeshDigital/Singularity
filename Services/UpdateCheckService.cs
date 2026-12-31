using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Singularity.Configuration;
using Singularity.Views;

namespace Singularity.Services;

public interface IUpdateCheckService
{
    /// <summary>
    /// Checks GitHub Releases for a newer tagged version and shows a toast if one is found.
    /// Throttled to at most once per <see cref="UpdateCheckService.CheckInterval"/>, and never
    /// re-notifies for a version already shown. Safe to call on every app start — all failures
    /// (network, parsing, rate limiting) are caught and logged, never thrown.
    /// </summary>
    Task CheckForUpdatesAsync(CancellationToken ct = default);
}

/// <summary>
/// Single unauthenticated GET to the public GitHub Releases API, comparing the newest tag against
/// this build's own version. An alpha hears about newer alphas too; a finished version only about finished ones.
/// (GitHub's "latest release" leaves pre-releases out, and every Singularity release so far is one.) No telemetry, no account, no PII — just "is there a newer tag".
/// Opt-out via AppConfig.EnableUpdateCheck for consistency with this app's other network-touching
/// features (see AutoSearchService's own privacy-first framing).
/// </summary>
public sealed class UpdateCheckService : IUpdateCheckService
{
    private const string ApiUrl = "https://api.github.com/repos/MeshDigital/Singularity/releases?per_page=30";
    private const string UserAgent = "Singularity/2.0 ( https://github.com/MeshDigital/Singularity )";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(12);

    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;
    private readonly INotificationService _notificationService;
    private readonly ILogger<UpdateCheckService> _logger;
    private readonly HttpClient _httpClient;

    public UpdateCheckService(
        AppConfig config,
        ConfigManager configManager,
        INotificationService notificationService,
        ILogger<UpdateCheckService> logger)
    {
        _config = config;
        _configManager = configManager;
        _notificationService = notificationService;
        _logger = logger;

        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        _httpClient.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
    }

    public async Task CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (!_config.EnableUpdateCheck)
            return;

        if (_config.LastUpdateCheckUtc.HasValue && DateTime.UtcNow - _config.LastUpdateCheckUtc.Value < CheckInterval)
            return;

        try
        {
            using var response = await _httpClient.GetAsync(ApiUrl, ct).ConfigureAwait(false);

            // Record the attempt regardless of outcome — a 404 (no releases yet) or a rate limit
            // shouldn't cause this to retry on every single app launch.
            _config.LastUpdateCheckUtc = DateTime.UtcNow;
            await _configManager.SaveAsync(_config).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("Update check: GitHub returned {Status}", response.StatusCode);
                return;
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);

            var currentVersionText = GetCurrentVersionText();
            if (FindNewer(doc.RootElement, currentVersionText) is not { } newer)
                return;

            var (tagName, releaseUrl) = newer;

            // Already told the user about this exact tag — don't repeat it every launch.
            if (string.Equals(_config.LastSeenUpdateVersion, tagName, StringComparison.OrdinalIgnoreCase))
                return;

            _config.LastSeenUpdateVersion = tagName;
            await _configManager.SaveAsync(_config).ConfigureAwait(false);

            _notificationService.Show(
                "Update Available",
                $"Singularity {tagName} is available — you're on {currentVersionText}. {releaseUrl}",
                NotificationType.Information,
                TimeSpan.FromSeconds(15));
        }
        catch (OperationCanceledException)
        {
            // App shutting down mid-check — nothing to log.
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Update check failed (non-fatal)");
        }
    }

    private static string GetCurrentVersionText()
    {
        return Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? "0.0.0";
    }

    /// <summary>The newest release in GitHub's list that is newer than this build, or null.</summary>
    internal static (string Tag, string Url)? FindNewer(JsonElement releases, string currentVersion)
    {
        if (releases.ValueKind != JsonValueKind.Array || ReleaseVersion.Parse(currentVersion) is not { } current) return null;
        (string Tag, string Url)? newest = null;
        var best = current;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            if (!release.TryGetProperty("tag_name", out var tagProp) || tagProp.GetString() is not { } tag) continue;
            if (ReleaseVersion.Parse(tag) is not { } version || version.CompareTo(best) <= 0) continue;
            bool isPre = version.IsPreRelease || (release.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True);
            if (isPre && !current.IsPreRelease) continue;
            best = version;
            newest = (tag, release.TryGetProperty("html_url", out var url) && url.GetString() is { } u ? u : "https://github.com/MeshDigital/Singularity/releases");
        }
        return newest;
    }
}

/// <summary>
/// A release's version, "2.0.0-alpha.1", ordered as semantic versions are: 0.2.5-alpha, 2.0.0-alpha.1, 2.0.0-alpha.2,
/// 2.0.0-beta.1, 2.0.0.
/// </summary>
internal sealed record ReleaseVersion(Version Core, string[] Pre) : IComparable<ReleaseVersion>
{
    public bool IsPreRelease => Pre.Length > 0;

    /// <summary>Reads a tag or version; a leading "v" and "+build" are left out. Null when it isn't one.</summary>
    public static ReleaseVersion? Parse(string text)
    {
        var trimmed = text.Trim().TrimStart('v', 'V').Split('+')[0];
        int dash = trimmed.IndexOf('-');
        var core = dash >= 0 ? trimmed[..dash] : trimmed;
        var pre = dash >= 0 ? trimmed[(dash + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        return Version.TryParse(core, out var version) ? new ReleaseVersion(version, pre) : null;
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        int c = Core.CompareTo(other.Core);
        if (c != 0) return c;
        if (!IsPreRelease || !other.IsPreRelease) return other.IsPreRelease.CompareTo(IsPreRelease);
        for (int i = 0; i < Math.Min(Pre.Length, other.Pre.Length); i++)
        {
            bool isNumber = int.TryParse(Pre[i], out int a), otherIsNumber = int.TryParse(other.Pre[i], out int b);
            c = isNumber && otherIsNumber ? a.CompareTo(b)
                : isNumber != otherIsNumber ? (isNumber ? -1 : 1)
                : string.CompareOrdinal(Pre[i], other.Pre[i]);
            if (c != 0) return c;
        }
        return Pre.Length.CompareTo(other.Pre.Length);
    }
}
