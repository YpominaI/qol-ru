namespace ServiceLib.Services;

internal static class QolReleaseNotification
{
    internal const string ReleasesUrl = "https://github.com/YpominaI/qol-ru/releases";
    private const int CurrentRevision = 1; // v7.25.6-qol.1
    private static readonly Regex TagPattern = new(
        @"^v(?<version>[0-9]+\.[0-9]+\.[0-9]+)-qol\.(?<revision>[0-9]+)(?:-beta\.(?<beta>[0-9]+))?$");

    internal static async Task<string?> CheckAsync(CheckUpdateItem settings)
    {
        if (!settings.NotifyQolReleases || !OperatingSystem.IsWindows()
            || !Version.TryParse(Utils.GetVersionInfo(), out var currentVersion))
        {
            return null;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var client = new DownloadService();
        try
        {
            var json = await client.TryDownloadString("https://api.github.com/repos/YpominaI/qol-ru/releases?per_page=30",
                settings.UpdateViaProxy, "v2rayN-QoL-RU", timeout.Token);
            return settings.NotifyQolReleases
                ? FindNewest(JsonUtils.Deserialize<List<GitHubRelease>>(json) ?? [], currentVersion, CurrentRevision)
                : null;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static string? FindNewest(IEnumerable<GitHubRelease> releases, Version installed, int installedRevision)
    {
        var newest = (Version: installed, Revision: installedRevision, Stability: 1, Beta: 0);
        string? tag = null;
        foreach (var release in releases)
        {
            if (release.Draft || release.TagName is null || release.Assets?.Any(asset =>
                    asset.Name?.EndsWith("-windows-x64.zip", StringComparison.OrdinalIgnoreCase) == true) != true)
            {
                continue;
            }
            var match = TagPattern.Match(release.TagName);
            if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var version)
                || version.Major != installed.Major
                || !int.TryParse(match.Groups["revision"].Value, out var revision))
            {
                continue;
            }
            var isBeta = match.Groups["beta"].Success;
            var beta = 0;
            if (isBeta && !int.TryParse(match.Groups["beta"].Value, out beta))
            {
                continue;
            }
            var candidate = (version, revision, isBeta ? 0 : 1, beta);
            if (candidate.CompareTo(newest) > 0 && isBeta == release.Prerelease)
            {
                newest = candidate;
                tag = release.TagName;
            }
        }
        return tag;
    }
}
