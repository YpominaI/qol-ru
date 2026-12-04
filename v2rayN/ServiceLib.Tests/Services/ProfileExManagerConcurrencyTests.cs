namespace ServiceLib.Tests.Services;

public class ProfileExManagerConcurrencyTests
{
    [Test]
    public async Task ParallelMeasurements_ShouldKeepOneResultPerProfile()
    {
        var manager = new ProfileExManager();
        const int profileCount = 420;

        Parallel.For(0, profileCount * 2, i =>
        {
            var profile = i % profileCount;
            var id = profile.ToString();
            if (i < profileCount)
            {
                manager.SetTestDelay(id, profile + 1);
            }
            else
            {
                manager.SetTestSpeed(id, profile + 1);
            }
        });

        var results = (await manager.GetProfileExs()).ToDictionary(item => item.IndexId);
        await results.Count.Should().BeEqualTo(profileCount);
        await results.Values.All(item => item.Delay > 0 && item.Delay == item.Speed).Should().BeTrue();
    }

    [Test]
    public async Task MaximumSort_ShouldFollowReordering()
    {
        var manager = new ProfileExManager();
        await manager.GetMaxSort().Should().BeEqualTo(0);

        manager.SetSort("first", 10);
        manager.SetSort("second", 20);
        await manager.GetMaxSort().Should().BeEqualTo(20);

        manager.SetSort("second", 5);
        await manager.GetMaxSort().Should().BeEqualTo(10);
        await manager.GetSort("second").Should().BeEqualTo(5);

        manager.SetSort("first", -2);
        manager.SetSort("second", -1);
        await manager.GetMaxSort().Should().BeEqualTo(-1);
        manager.SetTestDelay("new", 25);
        await manager.GetMaxSort().Should().BeEqualTo(0);
    }

    [Test]
    public async Task ReadResults_ShouldReturnStableSnapshot()
    {
        var manager = new ProfileExManager();
        manager.SetTestSpeed("node", 2.5m);
        var snapshot = await manager.GetProfileExs();

        manager.SetTestSpeed("node", 3.5m);

        await snapshot.Single().Speed.Should().BeEqualTo(2.5m);
        await (await manager.GetProfileExs()).Single().Speed.Should().BeEqualTo(3.5m);
    }
}
