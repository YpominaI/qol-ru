using System.IO.Compression;

namespace ServiceLib.Tests.Services;

public class RussianRulesCacheTests
{
    [Test]
    public async Task GetLocalPath_ShouldFallBackWhenAPreviouslyValidCacheIsTruncated()
    {
        const string tag = "geosite-qol-cache-validation-test";
        var cached = RussianRulesCache.GetPath(tag);
        var bundled = Path.Combine(Utils.GetBinPath("srss"), "ruv1", $"{tag}.srs");
        Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        Directory.CreateDirectory(Path.GetDirectoryName(bundled)!);

        try
        {
            using (var file = File.Create(bundled))
            {
                file.Write("SRS\u0001"u8);
                using var payload = new ZLibStream(file, CompressionMode.Compress);
                // One default rule: network=tcp.
                payload.Write(new byte[] { 1, 0, 1, 1, 3, (byte)'t', (byte)'c', (byte)'p', 0xff, 0 });
            }

            var complete = File.ReadAllBytes(bundled);
            File.WriteAllBytes(cached, complete);
            await RussianRulesCache.GetLocalPath(tag).Should().BeEqualTo(cached);

            File.WriteAllBytes(cached, complete[..12]);
            await RussianRulesCache.GetLocalPath(tag).Should().BeEqualTo(bundled);

            File.WriteAllBytes(cached, complete[..^1]);
            await RussianRulesCache.GetLocalPath(tag).Should().BeEqualTo(bundled);

            File.WriteAllBytes(cached, complete);
            await RussianRulesCache.GetLocalPath(tag).Should().BeEqualTo(cached);
        }
        finally
        {
            File.Delete(cached);
            File.Delete(bundled);
        }
    }
}
