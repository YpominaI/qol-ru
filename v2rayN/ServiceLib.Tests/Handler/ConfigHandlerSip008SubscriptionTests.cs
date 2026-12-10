using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Handler;

[NotInParallel]
public class ConfigHandlerSip008SubscriptionTests
{
    [Test]
    [Arguments("8388", true)]
    [Arguments("\"8388\"", true)]
    [Arguments("8388", false)]
    [Arguments("\"8388\"", false)]
    public async Task AddBatchServers_ImportsSip008AndKeepsProfilesOnInvalidRefresh(string port, bool useObject)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        SQLiteHelper.Instance.CreateTable<SubItem>();
        SQLiteHelper.Instance.CreateTable<ProfileItem>();
        var subId = $"sub-{Guid.NewGuid():N}";

        try
        {
            var count = await ConfigHandler.AddBatchServers(config, CreateDocument(port, useObject), subId, true);

            await count.Should().BeEqualTo(1);
            var imported = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await imported.ConfigType.Should().BeEqualTo(EConfigType.Shadowsocks);
            await imported.Address.Should().BeEqualTo("example.invalid");
            await imported.Port.Should().BeEqualTo(8388);
            config.IndexId = imported.IndexId;

            var invalidDocument = CreateDocument("\"bad port\"", useObject);
            var failed = await ConfigHandler.AddBatchServers(config, invalidDocument, subId, true);

            await (failed <= 0).Should().BeTrue();
            var retained = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await retained.IndexId.Should().BeEqualTo(imported.IndexId);
            await config.IndexId.Should().BeEqualTo(imported.IndexId);
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, true);
        }
    }

    [Test]
    public async Task ResolveSip008_KeepsValidServersWhenAnotherPortIsInvalid()
    {
        const string document = """
            {"version":1,"servers":[
                {"server":"invalid.example","server_port":65536,"method":"aes-256-gcm","password":"example"},
                {"server":"valid.example","server_port":8388,"method":"aes-256-gcm","password":"example"}
            ]}
            """;

        var resolved = ShadowsocksFmt.ResolveSip008(document);

        await resolved.Should().NotBeNull();
        await resolved!.Should().HaveCount(1);
        await resolved[0].Address.Should().BeEqualTo("valid.example");
        await resolved[0].Port.Should().BeEqualTo(8388);
    }

    private static string CreateDocument(string port, bool useObject)
    {
        var server = $$"""
            {"server":"example.invalid","server_port":{{port}},"method":"aes-256-gcm","password":"example"}
            """;
        return useObject ? $$"""{"version":1,"servers":[{{server}}]}""" : $"[{server}]";
    }
}
