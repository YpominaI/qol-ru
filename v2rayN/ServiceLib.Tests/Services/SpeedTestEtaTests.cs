namespace ServiceLib.Tests.Services;

public class SpeedTestEtaTests
{
    [Test]
    public async Task Eta_ShouldCountDownBetweenSamplesAndIgnoreBriefBursts()
    {
        var eta = new SpeedTestEta();
        await eta.Update(0, 100, TimeSpan.FromSeconds(1)).Should().BeEmpty();
        await eta.Update(1, 100, TimeSpan.FromSeconds(3)).Should().BeEmpty();
        await eta.Update(5, 100, TimeSpan.FromSeconds(4)).Should().BeEmpty();
        await eta.Update(10, 100, TimeSpan.FromSeconds(5)).Should().BeEqualTo("≈ 0:45");
        await eta.Update(10, 100, TimeSpan.FromSeconds(6)).Should().BeEqualTo("≈ 0:44");
        await eta.Update(30, 100, TimeSpan.FromSeconds(7)).Should().BeEqualTo("≈ 0:43");
        await eta.Update(30, 100, TimeSpan.FromSeconds(10)).Should().BeEqualTo("≈ 0:27");
        await eta.Update(100, 100, TimeSpan.FromSeconds(11)).Should().BeEmpty();
    }

    [Test]
    public async Task Eta_ShouldWithdrawStaleEstimateAndAccountForThePause()
    {
        var eta = new SpeedTestEta();
        await eta.Update(10, 100, TimeSpan.FromSeconds(5)).Should().BeEqualTo("≈ 0:45");
        await eta.Update(10, 100, TimeSpan.FromSeconds(25)).Should().BeEmpty();
        await eta.Update(15, 100, TimeSpan.FromSeconds(26)).Should().BeEqualTo("≈ 0:58");
    }
}
