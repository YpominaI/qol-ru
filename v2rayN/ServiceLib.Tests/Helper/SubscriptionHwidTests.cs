namespace ServiceLib.Tests.Helper;

public class SubscriptionHwidTests
{
    [Test]
    [Arguments("happ://add/https://example.com/sub?token=a%2Bb", "https://example.com/sub?token=a%2Bb")]
    [Arguments("HAPP://ADD/https%3A%2F%2Fexample.com%2Fsub%3Ftoken%3Da%252Bb", "https://example.com/sub?token=a%2Bb")]
    [Arguments("happ://add/http://example.com/sub", null)]
    [Arguments("happ://add/https:///sub", null)]
    [Arguments("happ://add/https://example.com/sub?HWID=device", null)]
    [Arguments("happ://add/happ://crypt5/ciphertext", null)]
    [Arguments("happ://crypt4/ciphertext", null)]
    [Arguments("happ://crypt5/ciphertext", null)]
    public async Task HappImport_ShouldAcceptOnlyOpenHttpsLinks(string link, string? expected)
    {
        var parsed = SubscriptionHwid.TryUnwrapHappLink(link, out var endpoint);
        await parsed.Should().BeEqualTo(expected is not null);
        await (endpoint?.AbsoluteUri).Should().BeEqualTo(expected);
    }

    [Test]
    [Arguments("https://example.com/redirected", true)]
    [Arguments("http://example.com/redirected", false)]
    [Arguments("https://other.example.com/redirected", false)]
    [Arguments("https://example.com:8443/redirected", false)]
    [Arguments("https://user@example.com/redirected", false)]
    public async Task Redirect_ShouldKeepDeviceHeadersOnOriginalHttpsOrigin(string target, bool expected)
    {
        await SubscriptionHwid.IsSameEndpointOrigin(new Uri("https://example.com/sub"), new Uri(target))
            .Should().BeEqualTo(expected);
    }

    [Test]
    public async Task DeviceId_ShouldBeStableAndFitRemnawaveFormat()
    {
        var machineId = Guid.NewGuid();
        var deviceId = SubscriptionHwid.DeriveDeviceId(machineId);
        await deviceId.Length.Should().BeEqualTo(64);
        await deviceId.All(Uri.IsHexDigit).Should().BeTrue();
        await (deviceId == SubscriptionHwid.DeriveDeviceId(machineId)).Should().BeTrue();
        await (deviceId == SubscriptionHwid.DeriveDeviceId(Guid.NewGuid())).Should().BeFalse();
    }

    [Test]
    public async Task ProviderHwid_ShouldBeStableForTheSameHostAndDifferAcrossHosts()
    {
        var machineId = Guid.NewGuid();
        var id = SubscriptionHwid.DeriveProviderDeviceId(machineId, new("https://example.com/sub?a=1"));
        await id.Length.Should().BeEqualTo(64);
        await SubscriptionHwid.DeriveProviderDeviceId(machineId, new("https://EXAMPLE.COM./another"))
            .Should().BeEqualTo(id);
        await SubscriptionHwid.DeriveProviderDeviceId(machineId, new("https://other.example.com/sub"))
            .Should().NotBeEqualTo(id);
        await SubscriptionHwid.DeriveDeviceId(machineId).Should().NotBeEqualTo(id);
    }

    [Test]
    [Arguments("x-hwid-not-supported")]
    [Arguments("x-hwid-max-devices-reached")]
    [Arguments("x-hwid-limit")]
    public async Task HwidRejection_ShouldBeRecognizedBeforeImport(string header)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.Add(header, "true");
        var expected = header == "x-hwid-not-supported" ? ResUI.SubHwidRequired : ResUI.SubHwidDeviceLimit;

        string? actual = null;
        try
        {
            SubscriptionHwid.CheckResponse(response);
        }
        catch (SubscriptionHwidException error)
        {
            actual = error.Message;
        }
        await actual.Should().BeEqualTo(expected);
    }
}
