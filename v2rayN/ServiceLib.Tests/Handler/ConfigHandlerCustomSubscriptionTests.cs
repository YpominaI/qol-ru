using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Handler;

[NotInParallel]
public class ConfigHandlerCustomSubscriptionTests
{
    private const string FullXrayConfigs = """
        [
          {"remarks":"custom-1","inbounds":[{"tag":"socks","listen":"127.0.0.1","port":10808,"protocol":"socks","settings":{"auth":"noauth","udp":true}}],"outbounds":[{"tag":"proxy","protocol":"vless","settings":{"vnext":[{"address":"127.0.0.1","port":443,"users":[{"id":"00000000-0000-0000-0000-000000000001","encryption":"none"}]}]},"streamSettings":{"network":"tcp"}}],"routing":{"domainStrategy":"AsIs","rules":[]}},
          {"remarks":"custom-2","inbounds":[{"tag":"socks","listen":"127.0.0.1","port":10808,"protocol":"socks","settings":{"auth":"noauth","udp":true}}],"outbounds":[{"tag":"proxy","protocol":"vless","settings":{"vnext":[{"address":"127.0.0.1","port":443,"users":[{"id":"00000000-0000-0000-0000-000000000001","encryption":"none"}]}]},"streamSettings":{"network":"tcp"}}],"routing":{"domainStrategy":"AsIs","rules":[]}}
        ]
        """;

    [Test]
    public async Task AddBatchServers_FullConfigsFromSubscription_InheritSubscriptionPreSocksPort()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        SQLiteHelper.Instance.CreateTable<SubItem>();
        SQLiteHelper.Instance.CreateTable<ProfileItem>();

        var subId = $"sub-{Guid.NewGuid():N}";
        await SQLiteHelper.Instance.ReplaceAsync(new SubItem
        {
            Id = subId,
            Remarks = "sub",
            Url = "http://127.0.0.1/sub",
            PreSocksPort = 10808,
        });

        var count = await ConfigHandler.AddBatchServers(config, FullXrayConfigs, subId, true);
        var profiles = await AppManager.Instance.ProfileItems(subId) ?? [];

        await count.Should().BeEqualTo(2);
        await profiles.Should().HaveCount(2);
        foreach (var profile in profiles)
        {
            await profile.ConfigType.Should().BeEqualTo(EConfigType.Custom);
            await profile.PreSocksPort.Should().BeEqualTo(10808);
        }
    }

    [Test]
    public async Task AddBatchServers_FailedRefreshKeepsCustomProfilesUntilSuccessfulReplacement()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        SQLiteHelper.Instance.CreateTable<SubItem>();
        SQLiteHelper.Instance.CreateTable<ProfileItem>();

        var subId = $"sub-{Guid.NewGuid():N}";
        var manualSource = Utils.GetTempPath($"{Guid.NewGuid():N}.json");
        try
        {
            await ConfigHandler.AddBatchServers(config, FullXrayConfigs, subId, true);
            var oldProfiles = (await AppManager.Instance.ProfileItems(subId))!;
            var active = oldProfiles.Single(profile => profile.Remarks == "custom-1");
            config.IndexId = active.IndexId;
            await File.WriteAllTextAsync(manualSource, "{}");
            var manual = new ProfileItem { Subid = subId, IsSub = false, Address = manualSource, Remarks = "manual" };
            await ConfigHandler.AddCustomServer(config, manual, true);

            var invalidData = Convert.ToBase64String(Encoding.UTF8.GetBytes("not a valid profile"));
            var failed = await ConfigHandler.AddBatchServers(config, invalidData, subId, true);

            await (failed <= 0).Should().BeTrue();
            await config.IndexId.Should().BeEqualTo(active.IndexId);
            var afterFailure = (await AppManager.Instance.ProfileItems(subId))!;
            await afterFailure.Should().HaveCount(3);
            foreach (var old in oldProfiles)
            {
                await afterFailure.Should().Contain(profile => profile.IndexId == old.IndexId);
                await File.Exists(Utils.GetConfigPath(old.Address)).Should().BeTrue();
            }

            var count = await ConfigHandler.AddBatchServers(config, FullXrayConfigs, subId, true);

            await count.Should().BeEqualTo(2);
            var afterSuccess = (await AppManager.Instance.ProfileItems(subId))!;
            await afterSuccess.Should().HaveCount(3);
            await config.IndexId.Should().BeEqualTo(afterSuccess.Single(profile => profile.Remarks == active.Remarks).IndexId);
            await afterSuccess.Should().Contain(profile => profile.IndexId == manual.IndexId);
            await File.Exists(Utils.GetConfigPath(manual.Address)).Should().BeTrue();
            foreach (var old in oldProfiles)
            {
                await afterSuccess.Any(profile => profile.IndexId == old.IndexId).Should().BeFalse();
                await File.Exists(Utils.GetConfigPath(old.Address)).Should().BeFalse();
            }
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, false);
            File.Delete(manualSource);
        }
    }

    [Test]
    public async Task AddBatchServers_ShouldDeduplicateOnlyTheUpdatedSubscriptionWhenEnabled()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        SQLiteHelper.Instance.CreateTable<SubItem>();
        SQLiteHelper.Instance.CreateTable<ProfileItem>();
        var subId = $"sub-{Guid.NewGuid():N}";
        var otherId = $"sub-{Guid.NewGuid():N}";
        const string node = "vless://00000000-0000-0000-0000-000000000001@example.invalid:443";
        const string subscription = $"{node}#first\n{node}#second";
        try
        {
            await ConfigHandler.AddBatchServers(config, subscription, subId, true);
            await ConfigHandler.AddBatchServers(config, subscription, otherId, true);
            var before = (await AppManager.Instance.ProfileItems(subId))!;
            await before.Count.Should().BeEqualTo(2);
            var active = before.Single(profile => profile.Remarks == "first");
            config.IndexId = active.IndexId;
            config.GuiItem.DeduplicateAfterSubscriptionUpdate = true;

            await ConfigHandler.AddBatchServers(config, subscription, subId, true);

            var remaining = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await remaining.IndexId.Should().BeEqualTo(config.IndexId);
            await remaining.Remarks.Should().BeEqualTo("first");
            await (await AppManager.Instance.ProfileItems(otherId))!.Count.Should().BeEqualTo(2);
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, true);
            await ConfigHandler.RemoveServersViaSubid(config, otherId, true);
        }
    }
}
