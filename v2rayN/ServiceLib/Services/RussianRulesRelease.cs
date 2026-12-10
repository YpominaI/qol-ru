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

    internal static bool MatchesAssetHash(string name, ReadOnlySpan<byte> bytes) =>
        string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),
            Manifest.GetProperty("sha256").GetProperty(name).GetString(), StringComparison.OrdinalIgnoreCase);

    internal static async Task<byte[]> DownloadAsync(HttpClient client, string name, CancellationToken ct = default)
    {
        var bytes = await client.GetByteArrayAsync(GetAssetUrl(name), ct);
        if (!MatchesAssetHash(name, bytes))
        {
            throw new InvalidDataException($"RUv1 {name}: SHA-256 mismatch.");
        }
        return bytes;
    }
}
