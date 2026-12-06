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
}
