using System.IO.Compression;

namespace ServiceLib.Tests.Services;

public class RussianGeoDataTests
{
    [Test]
    [NotInParallel]
    [Arguments("download")]
    [Arguments("partial")]
    [Arguments("missing")]
    [Arguments("install")]
    [Arguments("success")]
    public async Task GeoUpdate_ShouldReportSuccessOnlyAfterDownloadAndInstall(string scenario)
    {
        SQLiteHelper.Instance.CreateTable<RoutingItem>();
        SQLiteHelper.Instance.CreateTable<DNSItem>();
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        var url = scenario == "download" ? "invalid://geo/" : "https://example.invalid/";
        var config = new Config { ConstItem = new ConstItem { GeoSourceUrl = url + "{0}.dat", SrsSourceUrl = url + "{1}.srs" } };
        var notifications = new ConcurrentQueue<(bool Success, string Message)>();
        var directory = Directory.CreateTempSubdirectory();
        var service = new UpdateService(config, (success, message) =>
        {
            notifications.Enqueue((success, message));
            return Task.CompletedTask;
        }) { GeoPath = name => Path.Combine(directory.FullName, name) };
        var target = Path.Combine(directory.FullName, "geoip.dat");
        var blockInstall = scenario == "install";
        var urls = new List<string>();
        try
        {
            if (blockInstall)
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                await File.WriteAllTextAsync(target, "previous");
            }
            if (scenario == "download")
            {
                await service.UpdateGeoFileAll(blProxy: false);
            }
            else
            {
                await service.UpdateGeoFileAll(async (requests, _, ct) =>
                {
                    foreach (var request in requests)
                    {
                        urls.Add(request.FileUrl);
                        if (scenario != "missing" || request.FileName != "geoip.dat")
                        {
                            await File.WriteAllTextAsync(request.FilePath, "updated", ct);
                        }
                    }
                    if (scenario == "partial")
                    {
                        throw new IOException("Incomplete transfer");
                    }
                }, blProxy: false);
                await urls.Contains("https://example.invalid/geoip.dat").Should().BeTrue();
                await urls.Contains("https://example.invalid/geosite-google.srs").Should().BeTrue();
            }
            var expected = scenario == "success";
            await notifications.Any(item => item.Success).Should().BeEqualTo(expected);
            await notifications.Last().Success.Should().BeEqualTo(expected);
            await string.IsNullOrWhiteSpace(notifications.Last().Message).Should().BeFalse();
            if (!blockInstall)
            {
                await (await File.ReadAllTextAsync(target)).Should().BeEqualTo(expected ? "updated" : "previous");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public async Task DownloadSmallFiles_ShouldPropagateBatchErrorToCaller()
    {
        await Assert.That(async () => await new DownloadService().DownloadSmallFilesAsync([], false))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task CustomRulesRefresh_ShouldReportFailureAndKeepUsableOfflineCopy()
    {
        var tag = $"geoip-qol-failed-refresh-{Guid.NewGuid():N}";
        var path = RussianRulesCache.GetPath(tag);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var config = new Config { ConstItem = new ConstItem { RussianRulesSource = "invalid://rules/{1}", RussianRulesMirrors = "" } };
        try
        {
            await File.WriteAllBytesAsync(path, SrsRule("tcp"));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-30));
            var failed = await RussianRulesCache.EnsureAsync(config, [tag], TimeSpan.Zero, proxyAvailable: false, allowDirect: true);
            await failed.Should().BeEquivalentTo(new[] { tag });
            await RussianRulesCache.GetLocalPath(tag).Should().BeEqualTo(path);
            var offline = await RussianRulesCache.EnsureAsync(config, [tag], null, proxyAvailable: false);
            await offline.Length.Should().BeEqualTo(0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task OfflineSelection_ShouldPreferVerifiedBundleOverDamagedCacheWithMatchingTags()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            byte[] data = [0x0a, 6, 0x0a, 2, (byte)'r', (byte)'u', 0x12, 0];
            var asset = new RussianRulesRelease.Asset("geoip.dat", Convert.ToHexString(SHA256.HashData(data)));
            var cache = Path.Combine(directory.FullName, "ruv1-geoip.dat");
            var bundled = Path.Combine(directory.FullName, "ruv1-bundled-geoip.dat");
            await File.WriteAllBytesAsync(cache, data);
            await File.WriteAllBytesAsync(bundled, data);
            var timestamp = File.GetLastWriteTimeUtc(cache);
            await RussianGeoData.GetLocalPath(directory.FullName, asset, ["ru"]).Should().BeEqualTo(cache);

            data[^2] = 0x1a;
            await File.WriteAllBytesAsync(cache, data);
            File.SetLastWriteTimeUtc(cache, timestamp);
            await RussianGeoData.GetLocalPath(directory.FullName, asset, ["ru"], revalidate: true).Should().BeEqualTo(bundled);
            await RussianGeoData.GetLocalPath(directory.FullName, asset, ["ru"]).Should().BeEqualTo(bundled);

            // Legacy or third-party files with no verified alternative still work offline.
            await File.WriteAllBytesAsync(bundled, data);
            await RussianGeoData.GetLocalPath(directory.FullName, asset, ["ru"], revalidate: true).Should().BeEqualTo(cache);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public async Task PinnedSrs_ShouldTolerateLockedTemporaryArchiveDuringCleanup()
    {
        var temporary = Path.GetTempFileName();
        try
        {
            using var locked = File.Open(temporary, FileMode.Open, FileAccess.Read, FileShare.None);
            await Assert.That(() => RussianRulesCache.TryDeleteTemporaryArchive(temporary)).ThrowsNothing();
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    [Test]
    public async Task PinnedSrs_ShouldReuseArchiveAndOnlyReplaceDifferentRules()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var rule = SrsRule("tcp");
            var bytes = SrsArchive(rule);
            var asset = new RussianRulesRelease.Asset("sing-box.zip", Convert.ToHexString(SHA256.HashData(bytes)));
            var archive = Path.Combine(directory.FullName, "cache", asset.Name);
            var target = Path.Combine(directory.FullName, "geosite-google.srs");
            using var handler = new PinnedAssetHandler(bytes);
            using var client = new HttpClient(handler);
            Task Install() => RussianRulesCache.InstallPinnedAsync(client, ["geosite-google"], directory.FullName,
                asset, archive, CancellationToken.None);

            await Install();
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddDays(-30));
            var timestamp = File.GetLastWriteTimeUtc(target);
            await Install();
            await handler.RequestCount.Should().BeEqualTo(1);
            await File.GetLastWriteTimeUtc(target).Should().BeEqualTo(timestamp);

            await File.WriteAllBytesAsync(target, SrsRule("udp"));
            File.SetLastWriteTimeUtc(target, timestamp);
            await Install();
            await handler.RequestCount.Should().BeEqualTo(1);
            await (await File.ReadAllBytesAsync(target)).SequenceEqual(rule).Should().BeTrue();

            await File.WriteAllBytesAsync(archive, SrsArchive(SrsRule("udp")));
            await Install();
            await handler.RequestCount.Should().BeEqualTo(2);
            await (await File.ReadAllBytesAsync(target)).SequenceEqual(rule).Should().BeTrue();
            await (await File.ReadAllBytesAsync(archive)).SequenceEqual(bytes).Should().BeTrue();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static byte[] SrsRule(string network)
    {
        using var file = new MemoryStream();
        file.Write("SRS\u0001"u8);
        using (var payload = new ZLibStream(file, CompressionMode.Compress, leaveOpen: true))
        {
            payload.Write([1, 0, 1, 1, 3, .. Encoding.ASCII.GetBytes(network), 0xff, 0]);
        }
        return file.ToArray();
    }

    private static byte[] SrsArchive(byte[] rule)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("rule-set-geosite/geosite-google.srs").Open();
            entry.Write(rule);
        }
        return file.ToArray();
    }

    [Test]
    [Arguments("ruv1-geoip.dat", "ruv1-geoip.dat")]
    [Arguments("ruv1-bundled-geoip.dat", "ruv1-geoip.dat")]
    [Arguments("ruv1-bundled-geoip.dat", "geoip.dat")]
    [Arguments("geoip.dat", "geoip.dat")]
    public async Task PinnedDownload_ShouldReuseVerifiedLocalDataWithoutChangingDate(string localName, string targetName)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            byte[] data = [0x0a, 6, 0x0a, 2, (byte)'r', (byte)'u', 0x12, 0];
            var asset = new RussianRulesRelease.Asset("geoip.dat", Convert.ToHexString(SHA256.HashData(data)));
            var local = Path.Combine(directory.FullName, localName);
            var target = Path.Combine(directory.FullName, targetName);
            await File.WriteAllBytesAsync(local, data);
            File.SetLastWriteTimeUtc(local, DateTime.UtcNow.AddDays(-30));
            var timestamp = File.GetLastWriteTimeUtc(local);
            using var handler = new PinnedAssetHandler(data);
            using var client = new HttpClient(handler);

            await RussianGeoData.InstallPinnedAsync(client, asset, target, ["ru"]);
            await handler.RequestUri.Should().BeNull();
            await File.GetLastWriteTimeUtc(local).Should().BeEqualTo(timestamp);
            if (targetName == "geoip.dat")
            {
                await (await File.ReadAllBytesAsync(target)).SequenceEqual(data).Should().BeTrue();
                await File.GetLastWriteTimeUtc(target).Should().BeEqualTo(timestamp);
            }
            else if (target != local)
            {
                await File.Exists(target).Should().BeFalse();
            }
            await Assert.That(async () => await RussianGeoData.InstallPinnedAsync(client, asset, target, ["missing"]))
                .Throws<InvalidDataException>();
            await handler.RequestUri.Should().BeNull();

            // Same length, date and tags, but the nested field is different.
            var damaged = data.ToArray();
            damaged[^2] = 0x1a;
            await File.WriteAllBytesAsync(local, damaged);
            File.SetLastWriteTimeUtc(local, timestamp);
            if (target != local)
            {
                File.Delete(target);
            }
            await RussianGeoData.InstallPinnedAsync(client, asset, target, ["ru"]);
            await handler.RequestUri.Should().NotBeNull();
            await (await File.ReadAllBytesAsync(target)).SequenceEqual(data).Should().BeTrue();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public async Task PinnedDownload_ShouldRejectUnexpectedBytesAndKeepExistingFile()
    {
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "geoip.dat");
        try
        {
            byte[] original = [0x0a, 4, 0x0a, 2, (byte)'r', (byte)'u'];
            await File.WriteAllBytesAsync(path, original);
            using var handler = new PinnedAssetHandler(original);
            using var client = new HttpClient(handler);
            await Assert.That(async () => await RussianGeoData.InstallPinnedAsync(client, "geoip.dat", path, ["ru"]))
                .Throws<InvalidDataException>();
            await handler.RequestUri!.AbsolutePath.Should().EndWith("/releases/download/202612061225/geoip.dat");
            await (await File.ReadAllBytesAsync(path)).SequenceEqual(original).Should().BeTrue();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public async Task NameOnlyGeoEntry_ShouldNotInvalidateTheList()
    {
        var path = Path.GetTempFileName();
        try
        {
            // First entry has only a name ("ru"); the second has an empty nested entry.
            await File.WriteAllBytesAsync(path, [0x0a, 4, 0x0a, 2, (byte)'r', (byte)'u',
                0x0a, 6, 0x0a, 2, (byte)'c', (byte)'n', 0x12, 0]);
            await RussianGeoData.ContainsTags(path, ["ru", "cn"]).Should().BeTrue();
            await RussianGeoData.ContainsTags(path, ["absent"]).Should().BeFalse();

            await File.WriteAllBytesAsync(path, [0x0a, 3, 0x0a, 2, (byte)'r', (byte)'u']);
            await RussianGeoData.ContainsTags(path, ["ru"]).Should().BeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class PinnedAssetHandler(byte[] bytes) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
