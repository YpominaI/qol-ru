using System.Runtime.Versioning;

namespace ServiceLib.Tests.Handler;

[SupportedOSPlatform("windows")]
public class WindowsProxyCleanupTests
{
    [Test]
    public async Task StartupRecovery_ShouldRequireTheOwnedLocalPortWithoutAListener()
    {
        var endpoint = "http=http://127.0.0.1:10808;https=http://127.0.0.1:10808";
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(endpoint, 2, 10808, 10813, []).Should().BeTrue();
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(endpoint, 2, 10808, 10813, [10808]).Should().BeFalse();
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(endpoint, 2, 10809, 10813, []).Should().BeFalse();
        await WindowsProxyCleanup.CanRecoverStaleEndpoint("example.invalid:10808", 2, 10808, 10813, []).Should().BeFalse();

        const string pac = "http://127.0.0.1:10813/pac?t=1";
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(pac, 4, 10808, 10813, []).Should().BeTrue();
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(pac, 4, 10808, 10813, [10813]).Should().BeFalse();
        await WindowsProxyCleanup.CanRecoverStaleEndpoint(pac, 4, 10808, 10813, [10808]).Should().BeFalse();
    }

    [Test]
    public async Task Cleanup_ShouldMatchTheExactProxyAndFlagsFromTheSettingsSnapshot()
    {
        const string ownedEndpoint = "127.0.0.1:10808";
        var fakeSettings = (Flags: 3, Endpoint: "127.0.0.1:20808");
        await ProxySettingWindows.IsMatchingProxy(fakeSettings.Flags, fakeSettings.Endpoint, ownedEndpoint, 2).Should().BeFalse();
        fakeSettings.Endpoint = ownedEndpoint;
        await ProxySettingWindows.IsMatchingProxy(fakeSettings.Flags, fakeSettings.Endpoint, ownedEndpoint, 2).Should().BeTrue();
        fakeSettings.Flags = 11;
        await ProxySettingWindows.IsMatchingProxy(fakeSettings.Flags, fakeSettings.Endpoint, ownedEndpoint, 2).Should().BeFalse();
    }
}
