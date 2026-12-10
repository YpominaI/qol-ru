using System.IO.Compression;

namespace ServiceLib.Services;

public static class RussianRulesCache
{
    private const int MaxFileSize = 32 * 1024 * 1024;
    private const int MaxArchiveSize = 64 * 1024 * 1024;
    private const int MaxInflatedSize = 256 * 1024 * 1024;
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);
    private static readonly ConcurrentDictionary<string, (long Length, DateTime WriteTimeUtc, bool Valid)> Validations = new();

    public static bool IsRussianPreset(RoutingItem? routing) =>
        routing?.Id is RussianRoutingPresets.ZapretExceptRuId or RussianRoutingPresets.ZapretBlockedId
        || routing?.Remarks?.StartsWith("RUv1", StringComparison.OrdinalIgnoreCase) == true
        || Uri.TryCreate(routing?.Url, UriKind.Absolute, out var url)
        && url.AbsolutePath.Contains("/russia-v2ray-custom-routing-list/", StringComparison.OrdinalIgnoreCase);

    public static bool IsGeoTag(string? tag) => tag is { Length: > 6 and <= 128 }
        && (tag.StartsWith("geoip-", StringComparison.Ordinal) || tag.StartsWith("geosite-", StringComparison.Ordinal))
        && tag.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '@');

    public static string GetPath(string tag) => Path.Combine(Utils.GetBinPath("srss"), "runetfreedom", $"{tag}.srs");

    public static bool IsCached(string tag) => IsValidFile(GetPath(tag));

    internal static string? GetLocalPath(string tag)
    {
        if (!IsGeoTag(tag))
        {
            return null;
        }
        var cachedPath = GetPath(tag);
        if (IsValidFile(cachedPath))
        {
            return cachedPath;
        }
        var bundledPath = Path.Combine(Utils.GetBinPath("srss"), "ruv1", $"{tag}.srs");
        if (IsValidFile(bundledPath))
        {
            return bundledPath;
        }

        if (tag is "geoip-private" or "geosite-private" or "geosite-category-ads-all")
        {
            var commonPath = Path.Combine(Utils.GetBinPath("srss"), $"{tag}.srs");
            if (IsValidFile(commonPath))
            {
                return commonPath;
            }
        }
        return null;
    }

    private static bool IsValidFile(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                Validations.TryRemove(path, out _);
                return false;
            }
            if (Validations.TryGetValue(path, out var previous)
                && previous.Length == file.Length && previous.WriteTimeUtc == file.LastWriteTimeUtc)
            {
                return previous.Valid;
            }

            var valid = HasCompleteSrsPayload(path);
            Validations[path] = (file.Length, file.LastWriteTimeUtc, valid);
            return valid;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static DateTime? GetLastUpdate()
    {
        try
        {
            var srs = Utils.GetBinPath("srss");
            return new[] { Path.Combine(srs, "runetfreedom"), Path.Combine(srs, "ruv1") }
                .Where(Directory.Exists)
                .SelectMany(directory => Directory.EnumerateFiles(directory, "*.srs"))
                .Where(file => IsGeoTag(Path.GetFileNameWithoutExtension(file)) && IsValidFile(file))
                .Select(file => (DateTime?)File.GetLastWriteTime(file)).Max();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logging.SaveLog(nameof(RussianRulesCache), ex);
            return null;
        }
    }

    public static string[] GetPresetTags(RoutingItem routing) =>
        (JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet) ?? [])
        .Where(rule => rule.Enabled)
        .SelectMany(rule => (rule.Domain ?? []).Concat(rule.Ip ?? []))
        .Where(item => item.StartsWith(Global.GeoIPPrefix, StringComparison.Ordinal)
            || item.StartsWith(Global.GeoSitePrefix, StringComparison.Ordinal))
        .Select(item => item.Replace(':', '-'))
        .Where(IsGeoTag)
        .Distinct()
        .ToArray();

    public static string GetStatus(RoutingItem routing)
    {
        var config = AppManager.Instance.Config;
        if (!IsRussianPreset(routing) || config?.ConstItem.EnableRussianRulesCache != true)
        {
            return string.Empty;
        }

        var tags = GetPresetTags(routing);
        var files = tags.Select(tag =>
        {
            if (!AppManager.Instance.IsRunningCore(ECoreType.Xray))
            {
                return GetLocalPath(tag);
            }
            var split = tag.IndexOf('-');
            return RussianGeoData.GetLocalPath(tag[..split], [tag[(split + 1)..]]);
        }).ToArray();
        var missing = tags.Where((tag, index) => files[index] is null).ToArray();
        if (missing.Length > 0)
        {
            return $"Локальные списки не загружены: {string.Join(", ", missing)}";
        }
        if (tags.Length == 0)
        {
            return string.Empty;
        }
        var oldestUpdate = files.Min(file => File.GetLastWriteTimeUtc(file!));
        var interval = config.GuiItem.AutoUpdateInterval;
        var date = $"Дата обновления комплекта: {oldestUpdate.ToLocalTime():g}";
        return interval > 0 && DateTime.UtcNow - oldestUpdate >= TimeSpan.FromHours(interval)
            ? $"Локальные списки устарели. {date}"
            : date;
    }

    public static async Task<string[]> EnsureAsync(Config config, IEnumerable<string> tags, TimeSpan? maxAge,
        bool proxyAvailable, bool allowDirect = false, CancellationToken ct = default)
    {
        var required = tags.Where(IsGeoTag).Distinct().ToArray();
        await DownloadGate.WaitAsync(ct);
        try
        {
            var cutoff = maxAge is { } age ? DateTime.UtcNow - age : DateTime.MinValue;
            var pending = required.Where(tag => GetLocalPath(tag) is not { } path
                || File.GetLastWriteTimeUtc(path) < cutoff).ToArray();
            if (pending.Length == 0 || !proxyAvailable && !allowDirect)
            {
                return required.Where(tag => GetLocalPath(tag) is null).ToArray();
            }

            using var client = CreateDownloadClient(proxyAvailable);
            var source = config.ConstItem.RussianRulesSource?.Trim();
            var mirrors = (config.ConstItem.RussianRulesMirrors ?? RussianRulesRelease.LegacySrsMirror).Split(
                ['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var usePinnedSource = string.IsNullOrEmpty(source) || source == RussianRulesRelease.LegacySrsSource;
            var customSources = (usePinnedSource ? mirrors : [source!, .. mirrors])
                .Where(mirror => mirror != RussianRulesRelease.LegacySrsMirror
                    && mirror != RussianRulesRelease.LegacySrsSource).ToArray();
            var directory = Path.GetDirectoryName(GetPath("geoip-ru"))!;
            if (usePinnedSource)
            {
                // A fixed release does not get fresher. Fetch it only for missing rules.
                await TryInstallPinnedAsync(client, pending.Where(tag => GetLocalPath(tag) is null), directory, ct);
            }
            if (customSources.Length > 0)
            {
                var customPending = usePinnedSource ? pending.Where(tag => GetLocalPath(tag) is null) : pending;
                await Parallel.ForEachAsync(customPending,
                    new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                    async (tag, token) => await DownloadAsync(client, tag, customSources, token));
            }
            if (!usePinnedSource && mirrors.Contains(RussianRulesRelease.LegacySrsMirror))
            {
                await TryInstallPinnedAsync(client, pending.Where(tag => GetLocalPath(tag) is null), directory, ct);
            }
            return required.Where(tag => GetLocalPath(tag) is null).ToArray();
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    public static async Task RefreshPresetsAsync(Config config, TimeSpan maxAge, CancellationToken ct = default)
    {
        if (!config.ConstItem.EnableRussianRulesCache || !CoreManager.Instance.HasRunningCore)
        {
            return;
        }

        var presets = (await AppManager.Instance.RoutingItems()).Where(IsRussianPreset).ToList();
        if (presets.Count == 0)
        {
            return;
        }

        if (AppManager.Instance.IsRunningCore(ECoreType.Xray))
        {
            await RussianGeoData.EnsureAsync(config, presets.SelectMany(GetPresetTags).Distinct().ToArray(),
                proxyAvailable: true, maxAge);
        }

        var cache = Path.GetDirectoryName(GetPath("geoip-ru"))!;
        var cachedTags = Directory.Exists(cache) ? Directory.EnumerateFiles(cache, "*.srs")
            .Select(Path.GetFileNameWithoutExtension).OfType<string>() : [];
        await EnsureAsync(config, presets.SelectMany(GetPresetTags).Concat(cachedTags), maxAge,
            proxyAvailable: true, ct: ct);
        AppEvents.RussianRulesCacheChanged.Publish();
    }

    internal static HttpClient CreateDownloadClient(bool proxyAvailable, long maxSize = MaxArchiveSize)
    {
        var handler = new SocketsHttpHandler { UseProxy = proxyAvailable };
        if (proxyAvailable)
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            handler.Proxy = new WebProxy($"socks5://{Global.Loopback}:{port}");
        }
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = maxSize,
        };
    }

    private static async Task TryInstallPinnedAsync(HttpClient client, IEnumerable<string> tags, string directory,
        CancellationToken ct)
    {
        try
        {
            await InstallPinnedAsync(client, tags, directory, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is
            (HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException))
        {
            Logging.SaveLog(nameof(RussianRulesCache), ex);
        }
    }

    internal static async Task InstallPinnedAsync(HttpClient client, IEnumerable<string> tags, string directory,
        CancellationToken ct)
    {
        var requested = tags.Where(IsGeoTag).Distinct().ToArray();
        if (requested.Length == 0)
        {
            return;
        }
        var bytes = await RussianRulesRelease.DownloadAsync(client, "sing-box.zip", ct);
        using var stream = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(stream);
        Directory.CreateDirectory(directory);
        foreach (var tag in requested)
        {
            ct.ThrowIfCancellationRequested();
            var type = tag[..tag.IndexOf('-')];
            var entry = archive.GetEntry($"rule-set-{type}/{tag}.srs");
            if (entry is null || entry.Length > MaxFileSize)
            {
                continue;
            }
            var target = Path.Combine(directory, $"{tag}.srs");
            var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
            try
            {
                entry.ExtractToFile(temporary);
                if (HasCompleteSrsPayload(temporary))
                {
                    File.Move(temporary, target, overwrite: true);
                    Validations.TryRemove(target, out _);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    private static async Task DownloadAsync(HttpClient client, string tag, string[] sources, CancellationToken ct)
    {
        var type = tag[..tag.IndexOf('-')];
        var target = GetPath(tag);
        foreach (var template in sources.Distinct())
        {
            var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
            try
            {
                var url = string.Format(template, type, tag, tag[(type.Length + 1)..]);
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                {
                    continue;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                var bytes = await client.GetByteArrayAsync(uri, timeout.Token);
                if (bytes.Length > MaxFileSize)
                {
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(temporary, bytes, ct);
                if (!HasCompleteSrsPayload(temporary))
                {
                    continue;
                }
                File.Move(temporary, target, overwrite: true);
                Validations.TryRemove(target, out _);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Logging.SaveLog($"{nameof(RussianRulesCache)}: {tag}", ex);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
    }

    private static bool HasCompleteSrsPayload(string path)
    {
        try
        {
            using var file = new SrsInput(path);
            if (file.Length <= 10)
            {
                return false;
            }

            Span<byte> header = stackalloc byte[4];
            file.ReadExactly(header);
            if (!header[..3].SequenceEqual("SRS"u8))
            {
                return false;
            }

            using var payload = new ZLibStream(file, CompressionMode.Decompress);
            Span<byte> buffer = stackalloc byte[4096];
            var size = 0;
            int count;
            while ((count = payload.Read(buffer)) != 0)
            {
                size += count;
                if (size > MaxInflatedSize)
                {
                    return false;
                }
            }
            return size > 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            return false;
        }
    }

    // ZLibStream permits truncated input by default. Require it to finish before input runs out.
    private sealed class SrsInput(string path) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            RequireData(base.Read(buffer, offset, count), count);

        public override int Read(Span<byte> buffer) => RequireData(base.Read(buffer), buffer.Length);

        private static int RequireData(int read, int requested) =>
            read == 0 && requested > 0 ? throw new EndOfStreamException() : read;
    }
}
