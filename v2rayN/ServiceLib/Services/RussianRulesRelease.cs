namespace ServiceLib.Services;

internal static class RussianRulesRelease
{
    internal const string LegacyDatSource =
        "https://github.com/runetfreedom/russia-v2ray-rules-dat/releases/latest/download/{0}.dat";
    internal const string LegacySrsSource =
        "https://raw.githubusercontent.com/runetfreedom/russia-v2ray-rules-dat/release/sing-box/rule-set-{0}/{1}.srs";
    internal const string LegacySrsMirror =
        "https://cdn.jsdelivr.net/gh/runetfreedom/russia-v2ray-rules-dat@release/sing-box/rule-set-{0}/{1}.srs";

    private static readonly JsonElement Manifest = ReadManifest();

    private static JsonElement ReadManifest()
    {
        using var document = JsonDocument.Parse(EmbedUtils.GetEmbedText("ServiceLib.Sample.ruv1-release.json"));
        return document.RootElement.Clone();
    }

    internal static string GetAssetUrl(string name) =>
        $"https://github.com/runetfreedom/russia-v2ray-rules-dat/releases/download/{Manifest.GetProperty("tag").GetString()}/{name}";

    internal static Asset GetAsset(string name) =>
        new(name, Manifest.GetProperty("sha256").GetProperty(name).GetString()!);

    internal sealed record Asset(string Name, string Sha256)
    {
        internal bool Matches(byte[] hash) =>
            string.Equals(Convert.ToHexString(hash), Sha256, StringComparison.OrdinalIgnoreCase);

        internal async Task<bool> MatchesFileAsync(string path, long maxSize, CancellationToken ct)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }
                using var file = File.OpenRead(path);
                return file.Length > 0 && file.Length <= maxSize && Matches(await SHA256.HashDataAsync(file, ct));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        internal async Task<byte[]> DownloadAsync(HttpClient client, CancellationToken ct = default)
        {
            var bytes = await client.GetByteArrayAsync(GetAssetUrl(Name), ct);
            if (!Matches(SHA256.HashData(bytes)))
            {
                throw new InvalidDataException($"RUv1 {Name}: SHA-256 mismatch.");
            }
            return bytes;
        }
    }
}
