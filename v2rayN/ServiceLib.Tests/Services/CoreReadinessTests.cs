using System.Net;
using System.Net.Sockets;

namespace ServiceLib.Tests.Services;

public class CoreReadinessTests
{
    [Test]
    [Arguments(0x00, true)]
    [Arguments(0xff, false)]
    public async Task WaitForProxyPort_ShouldRequireNoAuthSocks5Reply(int method, bool expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var probe = CoreManager.WaitForProxyPort(((IPEndPoint)listener.LocalEndpoint).Port, TimeSpan.FromSeconds(1));
        using var client = await listener.AcceptTcpClientAsync(cancellation.Token);
        using var stream = client.GetStream();
        var greeting = new byte[3];
        await stream.ReadExactlyAsync(greeting, cancellation.Token);
        await stream.WriteAsync(new byte[] { 0x05, (byte)method }, cancellation.Token);

        await (await probe).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task WaitForProxyPort_ShouldAllowSlowStartup()
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var probe = CoreManager.WaitForProxyPort(((IPEndPoint)listener.LocalEndPoint!).Port);

        await Task.Delay(TimeSpan.FromMilliseconds(5250), cancellation.Token);
        listener.Listen();
        using var client = await listener.AcceptAsync(cancellation.Token);
        using var stream = new NetworkStream(client);
        await stream.ReadExactlyAsync(new byte[3], cancellation.Token);
        await stream.WriteAsync(new byte[] { 0x05, 0x00 }, cancellation.Token);

        await (await probe).Should().BeTrue();
    }

    [Test]
    public async Task WaitForProxyPort_ShouldStopWhenCoreExits()
    {
        var ready = await CoreManager.WaitForProxyPort(10808, coreRunning: () => false);

        await ready.Should().BeFalse();
    }
}
