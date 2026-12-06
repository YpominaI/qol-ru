namespace ServiceLib.Services;

internal static class RussianGeoData
{
    private const int MaxFileSize = 128 * 1024 * 1024;
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);
    internal static string FileName(string type) => $"ruv1-{type}.dat";

    internal static string? GetLocalPath(string type, string[] tags)
    {
        var path = Utils.GetBinPath(FileName(type));
        if (ContainsTags(path, tags))
        {
            return path;
        }
        path = Utils.GetBinPath($"ruv1-bundled-{type}.dat");
        if (ContainsTags(path, tags))
        {
            return path;
        }
        path = Utils.GetBinPath($"{type}.dat");
        return ContainsTags(path, tags) ? path : null;
    }

    internal static async Task<bool> EnsureAsync(Config config, string[] tags, bool proxyAvailable, TimeSpan? maxAge = null)
    {
        await DownloadGate.WaitAsync();
        try
        {
            foreach (var group in tags.GroupBy(tag => tag[..tag.IndexOf('-')]))
            {
                var required = group.Select(tag => tag[(group.Key.Length + 1)..]).ToArray();
                var path = Utils.GetBinPath(FileName(group.Key));
                var existing = GetLocalPath(group.Key, required);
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

                using var handler = new SocketsHttpHandler { UseProxy = proxyAvailable };
                if (proxyAvailable)
                {
                    var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
                    handler.Proxy = new WebProxy($"socks5://{Global.Loopback}:{port}");
                }
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxFileSize };
                var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
                try
                {
                    var url = string.Format(Global.GeoFilesSources[1], group.Key);
                    var bytes = await client.GetByteArrayAsync(url);
                    await File.WriteAllBytesAsync(temporary, bytes);
                    if (!ContainsTags(temporary, required))
                    {
                        if (!usable)
                        {
                            return false;
                        }
                        continue;
                    }
                    File.Move(temporary, path, overwrite: true);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
                {
                    Logging.SaveLog(nameof(RussianGeoData), ex);
                    if (!usable)
                    {
                        return false;
                    }
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            return true;
        }
        finally
        {
            DownloadGate.Release();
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
                if (nameLength is <= 0 or > 256 || file.Position + nameLength >= end)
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
