namespace ServiceLib.Tests.Services;

public class XrayBatchPreflightTests
{
    [Test]
    [Arguments("8.8.8.8", true)]
    [Arguments("[2606:4700::1111]", true)]
    [Arguments("::ffff:8.8.8.8", true)]
    [Arguments("127.0.0.1", false)]
    [Arguments("::ffff:192.168.1.1", false)]
    [Arguments("100.64.0.1", false)]
    [Arguments("198.18.0.1", false)]
    [Arguments("203.0.113.1", false)]
    [Arguments("::1", false)]
    [Arguments("fd00::1", false)]
    [Arguments("fe80::1%12", false)]
    [Arguments("proxy.home.arpa", false)]
    [Arguments("example.com", false)]
    [Arguments("010.010.010.010", false)]
    public async Task IsUnencryptedVlessToPublicIp_ShouldRespectXrayIpExceptions(string address, bool rejected)
    {
        var profile = CreateVless(address, Global.None, Global.None);
        await XrayBatchPreflight.IsUnencryptedVlessToPublicIp(profile).Should().BeEqualTo(rejected);
    }

    [Test]
    [Arguments(Global.StreamSecurity, Global.None)]
    [Arguments(Global.StreamSecurityReality, Global.None)]
    [Arguments("", "mlkem768x25519.test")]
    public async Task IsUnencryptedVlessToPublicIp_ShouldKeepEncryptedProfiles(string streamSecurity, string encryption)
    {
        var profile = CreateVless("8.8.8.8", streamSecurity, encryption);
        await XrayBatchPreflight.IsUnencryptedVlessToPublicIp(profile).Should().BeFalse();
    }

    [Test]
    [Arguments("Xray 26.10.10 (Xray, Penetrates Everything.) 701af60 (go1.27.2 windows/amd64)\r\n", true)]
    [Arguments("Xray 26.10.10 (Custom build) 9999999 (go1.27.2 windows/amd64)", false)]
    [Arguments("Xray 26.10.1 (Xray) 701af60 (go1.27.2 windows/amd64)", false)]
    [Arguments("", false)]
    public async Task HasKnownTransportPolicy_ShouldMatchVerifiedRevision(string banner, bool known)
    {
        await XrayBatchPreflight.HasKnownTransportPolicy(banner).Should().BeEqualTo(known);
    }

    private static ProfileItem CreateVless(string address, string streamSecurity, string encryption)
    {
        var profile = new ProfileItem { ConfigType = EConfigType.VLESS, Address = address, StreamSecurity = streamSecurity };
        profile.SetProtocolExtra(profile.GetProtocolExtra() with { VlessEncryption = encryption });
        return profile;
    }
}
