namespace ServiceLib.Tests.Services;

public class RussianGeoDataTests
{
    [Test]
    public async Task PinnedDownload_ShouldRejectUnexpectedBytesAndKeepExistingFile()
    {
        var path = Path.GetTempFileName();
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
            File.Delete(path);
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

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
