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
}
