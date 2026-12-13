namespace ServiceLib.Services;

internal static class RussianGeoData
{
    private const int MaxFileSize = 128 * 1024 * 1024;
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);
    private static readonly ConcurrentDictionary<string, (long Length, DateTime WriteTimeUtc, byte[] Hash)> FileHashes = new();
    internal static string FileName(string type) => $"ruv1-{type}.dat";

    internal static string? GetLocalPath(string type, string[] tags, bool revalidate = false) =>
        GetLocalPath(Utils.GetBinPath(""), RussianRulesRelease.GetAsset($"{type}.dat"), tags, revalidate);

    internal static string? GetLocalPath(string directory, RussianRulesRelease.Asset asset, string[] tags, bool revalidate = false)
    {
        var cache = Path.Combine(directory, $"ruv1-{asset.Name}");
        var bundled = Path.Combine(directory, $"ruv1-bundled-{asset.Name}");
        if (ContainsTags(cache, tags))
        {
            // Only override the legacy cache priority when a verified alternative exists.
            if (File.Exists(bundled) && !IsPinned(cache, asset, revalidate)
                && IsPinned(bundled, asset, revalidate) && ContainsTags(bundled, tags))
            {
                return bundled;
            }
            return cache;
        }
        if (ContainsTags(bundled, tags))
        {
            return bundled;
        }
        var path = Path.Combine(directory, asset.Name);
        return ContainsTags(path, tags) ? path : null;
    }

    private static bool IsPinned(string path, RussianRulesRelease.Asset asset, bool revalidate)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is <= 0 or > MaxFileSize)
            {
                return false;
            }
            // Status is read once per tag. Core preparation verifies even unchanged timestamps.
            if (!revalidate && FileHashes.TryGetValue(path, out var previous)
                && previous.Length == file.Length && previous.WriteTimeUtc == file.LastWriteTimeUtc)
            {
                return asset.Matches(previous.Hash);
            }
            using var input = file.OpenRead();
            var hash = SHA256.HashData(input);
            FileHashes[path] = (file.Length, file.LastWriteTimeUtc, hash);
            return asset.Matches(hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static async Task<bool> EnsureAsync(Config config, string[] tags, bool proxyAvailable,
        TimeSpan? maxAge = null, CancellationToken ct = default)
    {
        await DownloadGate.WaitAsync(ct);
        try
        {
            var refreshed = true;
            foreach (var group in tags.GroupBy(tag => tag[..tag.IndexOf('-')]))
            {
                var required = group.Select(tag => tag[(group.Key.Length + 1)..]).ToArray();
                var path = Utils.GetBinPath(FileName(group.Key));
                var existing = GetLocalPath(group.Key, required, revalidate: maxAge is null);
                var usable = existing != null;
                if (existing != null && (maxAge is null || DateTime.UtcNow - File.GetLastWriteTimeUtc(existing) < maxAge))
                {
                    continue;
                }

                if (!config.ConstItem.EnableRussianRulesCache)
                {
                    if (!usable)
                    {
                        return false;
                    }
                    continue;
                }

                using var client = RussianRulesCache.CreateDownloadClient(proxyAvailable, MaxFileSize);
                try
                {
                    await InstallPinnedAsync(client, $"{group.Key}.dat", path, required, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is
                    (HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException))
                {
                    Logging.SaveLog(nameof(RussianGeoData), ex);
                    if (!usable)
                    {
                        return false;
                    }
                    refreshed = false;
                }
            }
            return refreshed;
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    internal static Task InstallPinnedAsync(HttpClient client, string asset, string path,
        string[] required, CancellationToken ct = default) =>
        InstallPinnedAsync(client, RussianRulesRelease.GetAsset(asset), path, required, ct);

    internal static async Task InstallPinnedAsync(HttpClient client, RussianRulesRelease.Asset asset, string path,
        string[] required, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(path)!;
        var cache = Path.Combine(directory, $"ruv1-{asset.Name}");
        var bundled = Path.Combine(directory, $"ruv1-bundled-{asset.Name}");
        var common = Path.Combine(directory, asset.Name);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            foreach (var local in new[] { path, cache, bundled, common }.Distinct())
            {
                if (!await asset.MatchesFileAsync(local, MaxFileSize, ct))
                {
                    continue;
                }
                if (!ContainsTags(local, required))
                {
                    throw new InvalidDataException($"RUv1 {asset.Name}: invalid data or missing tags.");
                }

                // A preset can use its bundled or common fallback in place. A global
                // Geo update needs the actual target, as does a stale higher-priority cache.
                if (local == path || path == cache && !File.Exists(cache) && (local == bundled || !File.Exists(bundled)))
                {
                    return;
                }
                File.Copy(local, temporary);
                if (!await asset.MatchesFileAsync(temporary, MaxFileSize, ct))
                {
                    throw new InvalidDataException($"RUv1 {asset.Name}: SHA-256 mismatch.");
                }
                File.Move(temporary, path, overwrite: true);
                return;
            }

            var bytes = await asset.DownloadAsync(client, ct);
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            if (!ContainsTags(temporary, required))
            {
                throw new InvalidDataException($"RUv1 {asset.Name}: invalid data or missing tags.");
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static Dictionary<string, string> GetExternalReferences(RoutingItem? routing)
    {
        var references = new Dictionary<string, string>();
        if (routing is null || !RussianRulesCache.IsRussianPreset(routing))
        {
            return references;
        }

        foreach (var group in RussianRulesCache.GetPresetTags(routing).GroupBy(tag => tag[..tag.IndexOf('-')]))
        {
            var tags = group.Select(tag => tag[(group.Key.Length + 1)..]).ToArray();
            var path = GetLocalPath(group.Key, tags);
            if (path == null)
            {
                continue;
            }
            var file = Path.GetFileName(path);
            if (file == $"{group.Key}.dat")
            {
                continue;
            }
            foreach (var tag in tags)
            {
                references.Add($"{group.Key}:{tag}", $"ext:{file}:{tag}");
            }
        }
        return references;
    }

    internal static bool ContainsTags(string path, IEnumerable<string> tags)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length == 0 || file.Length > MaxFileSize)
            {
                return false;
            }

            var missing = tags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            using var data = new BinaryReader(file);
            // Both Xray Geo lists are repeated field 1 messages with their name in field 1.
            while (file.Position < file.Length)
            {
                if (data.ReadByte() != 0x0a)
                {
                    return false;
                }
                var length = data.Read7BitEncodedInt();
                var end = file.Position + length;
                if (length <= 0 || end > file.Length || data.ReadByte() != 0x0a)
                {
                    return false;
                }
                var nameLength = data.Read7BitEncodedInt();
                if (nameLength is <= 0 or > 256 || file.Position + nameLength > end)
                {
                    return false;
                }
                missing.Remove(Encoding.UTF8.GetString(data.ReadBytes(nameLength)));
                file.Position = end;
            }
            return missing.Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return false;
        }
    }
}
