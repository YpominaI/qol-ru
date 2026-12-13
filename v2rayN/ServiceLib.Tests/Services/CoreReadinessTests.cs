using System.Net;
using System.Net.Sockets;
using ServiceLib.Tests.CoreConfig;
using ServiceLib.ViewModels;
using LoadResult = ServiceLib.Manager.CoreManager.LoadResult;

namespace ServiceLib.Tests.Services;

public class CoreReadinessTests
{
    [Test]
    [NotInParallel]
    public async Task LoadCore_ShouldReportFailureWhenExecutableIsMissing()
    {
        await Utils.StartupPath().Should().BeEqualTo(Utils.GetBaseDirectory());
        var config = CoreConfigTestFactory.CreateConfig();
        var node = CoreConfigTestFactory.CreateSocksNode(ECoreType.Xray);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        var manager = new CoreManager();
        var core = CoreInfoManager.Instance.GetCoreInfo(ECoreType.Xray)!;
        var savedExes = core.CoreExes;
        var savedConfig = AppManager.Instance.Config;
        var savedType = AppManager.Instance.RunningCoreType;
        try
        {
            CoreConfigTestFactory.BindAppManagerConfig(config);
            AppManager.Instance.RunningCoreType = ECoreType.Xray;
            core.CoreExes = [$"missing-{Guid.NewGuid():N}"];
            await manager.Init(config, (_, _) => Task.CompletedTask);
            var result = await manager.LoadCore(context, null);

            await manager.HasRunningCore.Should().BeFalse();
            await result.Should().BeEqualTo(LoadResult.CoreStartFailed);
            await (await manager.CanApplySystemProxyAsync(ESysProxyType.ForcedChange)).Should().BeFalse();
            await (await manager.CanApplySystemProxyAsync(ESysProxyType.Pac)).Should().BeFalse();
            await (await manager.CanApplySystemProxyAsync(ESysProxyType.ForcedClear)).Should().BeTrue();
            await AppManager.Instance.IsRunningCore(ECoreType.Xray).Should().BeFalse();
        }
        finally
        {
            core.CoreExes = savedExes;
            AppManager.Instance.RunningCoreType = savedType;
            CoreConfigTestFactory.BindAppManagerConfig(savedConfig);
        }
    }

    [Test]
    public async Task Reload_ShouldApplyProxyOnlyForRunningCoreAndResetFailedTun()
    {
        await MainWindowViewModel.GetReloadActions(LoadResult.CoreStartFailed, false, false).Should().BeEqualTo((false, false));
        await MainWindowViewModel.GetReloadActions(LoadResult.CoreStartFailed, false, true).Should().BeEqualTo((false, true));
        await MainWindowViewModel.GetReloadActions(LoadResult.NoChange, true, true).Should().BeEqualTo((false, false));
        await MainWindowViewModel.GetReloadActions(LoadResult.Started, false, true).Should().BeEqualTo((false, true));
        await MainWindowViewModel.GetReloadActions(LoadResult.Started, true, true).Should().BeEqualTo((true, false));
        await MainWindowViewModel.GetReloadActions(LoadResult.TunStartFailed, true, true).Should().BeEqualTo((true, true));
    }

    [Test]
    [Arguments(ESysProxyType.ForcedChange)]
    [Arguments(ESysProxyType.Pac)]
    public async Task CanceledTunElevation_ShouldResetTunAndKeepExistingProxy(ESysProxyType mode)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.SystemProxyItem.SysProxyType = mode;
        config.TunModeItem.EnableTun = true;
        var switchEnabled = true;

        await StatusBarViewModel.RequestTunElevationAsync(config, () => Task.FromResult(false), () => switchEnabled = false);

        await config.TunModeItem.EnableTun.Should().BeFalse();
        await switchEnabled.Should().BeFalse();
        await config.SystemProxyItem.SysProxyType.Should().BeEqualTo(mode);
    }

    [Test]
    [Arguments(ESysProxyType.ForcedChange)]
    [Arguments(ESysProxyType.Pac)]
    public async Task ManualProxyChange_NotReady_ShouldRetainPriorSelectionAndReportFailure(ESysProxyType requested)
    {
        var settings = new SystemProxyItem { SysProxyType = ESysProxyType.Unchanged };
        var selection = new StatusBarViewModel.ProxySelection();
        var result = await selection.ApplyAsync(settings, requested, true, () => Task.FromResult(false),
            () => throw new InvalidOperationException("Unexpected system update"));

        await settings.SysProxyType.Should().BeEqualTo(ESysProxyType.Unchanged);
        await result.Should().BeEqualTo(StatusBarViewModel.ProxyChange.Failed);
    }

    [Test]
    [Arguments(ESysProxyType.ForcedChange)]
    [Arguments(ESysProxyType.Pac)]
    public async Task ManualProxyChange_ShouldRetryDeferredSelection(ESysProxyType type)
    {
        var settings = new SystemProxyItem { SysProxyType = type };
        var selection = new StatusBarViewModel.ProxySelection();
        var applied = ESysProxyType.Unchanged;
        var result = await selection.ApplyAsync(settings, type, true, () => Task.FromResult(true), () =>
        {
            applied = settings.SysProxyType;
            return Task.FromResult(true);
        });

        await result.Should().BeEqualTo(StatusBarViewModel.ProxyChange.Applied);
        await applied.Should().BeEqualTo(type);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ProxyChange_LateProbeShouldNotOverrideManualClear(bool ready)
    {
        var settings = new SystemProxyItem { SysProxyType = ESysProxyType.Unchanged };
        var selection = new StatusBarViewModel.ProxySelection();
        var probe = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = selection.ApplyAsync(settings, ESysProxyType.Pac, true, () => probe.Task,
            () => throw new InvalidOperationException("Stale PAC update"));
        var cleared = await selection.ApplyAsync(settings, ESysProxyType.ForcedClear, true,
            () => Task.FromResult(true), () => Task.FromResult(true));
        probe.SetResult(ready);

        await cleared.Should().BeEqualTo(StatusBarViewModel.ProxyChange.Applied);
        await (await pending).Should().BeEqualTo(StatusBarViewModel.ProxyChange.Superseded);
        await settings.SysProxyType.Should().BeEqualTo(ESysProxyType.ForcedClear);
    }

    [Test]
    public async Task ProxyChange_FailedChoiceAfterManualPacWrite_ShouldSyncAppliedPac()
    {
        var settings = new SystemProxyItem { SysProxyType = ESysProxyType.Unchanged };
        var selection = new StatusBarViewModel.ProxySelection();
        var writing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pac = selection.ApplyAsync(settings, ESysProxyType.Pac, true,
            () => Task.FromResult(true), () => writing.Task);
        var next = selection.ApplyAsync(settings, ESysProxyType.ForcedChange, true,
            () => Task.FromResult(false), () => throw new InvalidOperationException("Unexpected system update"));
        writing.SetResult(true);

        var firstResult = await pac;
        var lastResult = await next;
        await firstResult.Should().BeEqualTo(StatusBarViewModel.ProxyChange.Superseded);
        await lastResult.Should().BeEqualTo(StatusBarViewModel.ProxyChange.Failed);
        await StatusBarViewModel.ProxySelection.ModeToSync(settings, firstResult).Should().BeNull();
        await StatusBarViewModel.ProxySelection.ModeToSync(settings, lastResult).Should().BeEqualTo(ESysProxyType.Pac);
    }

    [Test]
    public async Task ProxyChange_ClearWaitsForInFlightPacWrite()
    {
        var settings = new SystemProxyItem { SysProxyType = ESysProxyType.Pac };
        var selection = new StatusBarViewModel.ProxySelection();
        var writing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pac = selection.ApplyAsync(settings, ESysProxyType.Pac, false,
            () => Task.FromResult(true), () => writing.Task);
        var clear = selection.ApplyAsync(settings, ESysProxyType.ForcedClear, true,
            () => Task.FromResult(true), () => Task.FromResult(true));

        await clear.IsCompleted.Should().BeFalse();
        writing.SetResult(true);
        await (await pac).Should().BeEqualTo(StatusBarViewModel.ProxyChange.Superseded);
        await (await clear).Should().BeEqualTo(StatusBarViewModel.ProxyChange.Applied);
        await settings.SysProxyType.Should().BeEqualTo(ESysProxyType.ForcedClear);
    }

    [Test]
    [Arguments(ESysProxyType.ForcedChange, false)]
    [Arguments(ESysProxyType.Pac, false)]
    [Arguments(ESysProxyType.ForcedClear, true)]
    [Arguments(ESysProxyType.Unchanged, true)]
    public async Task ManualProxyChange_WithoutReadyCore_ShouldOnlyAllowCleanup(ESysProxyType type, bool update)
    {
        var manager = new CoreManager();
        var settings = new SystemProxyItem { SysProxyType = ESysProxyType.Unchanged };
        var result = await new StatusBarViewModel.ProxySelection().ApplyAsync(settings, type, true,
            () => manager.CanApplySystemProxyAsync(type), () => Task.FromResult(true));
        await result.Should().BeEqualTo(update ? StatusBarViewModel.ProxyChange.Applied : StatusBarViewModel.ProxyChange.Failed);
        await settings.SysProxyType.Should().BeEqualTo(update ? type : ESysProxyType.Unchanged);
    }

    [Test]
    [Arguments(-1, false)]
    [Arguments(0x00, true)]
    public async Task TunFailure_ShouldUseMainCoreOnlyAfterSuccessfulSocksHandshake(int method, bool applyProxy)
    {
        var result = CoreManager.GetStartResult(mainRunning: true, proxyReady: await ProbeSocksAsync(method),
            tunHelperRequired: true, helperRunning: false);
        await result.Should().BeEqualTo(applyProxy ? LoadResult.TunStartFailed : LoadResult.TunProxyNotReady);
        await MainWindowViewModel.GetReloadActions(result, hasRunningCore: true, tunRequested: true)
            .Should().BeEqualTo((applyProxy, true));
    }

    [Test]
    [Arguments(ESysProxyType.ForcedChange, false)]
    [Arguments(ESysProxyType.Pac, false)]
    [Arguments(ESysProxyType.ForcedClear, true)]
    [Arguments(ESysProxyType.Unchanged, true)]
    public async Task StatusBar_ShouldDeferOnlyProxyInstallationAtStartup(ESysProxyType type, bool updateAtStartup)
    {
        await StatusBarViewModel.ShouldApplyProxyAtStartup(type).Should().BeEqualTo(updateAtStartup);
    }

    [Test]
    [NotInParallel]
    [Arguments(403, 403, false)]
    [Arguments(500, 500, false)]
    [Arguments(204, 204, true)]
    [Arguments(500, 204, true)]
    [Arguments(204, 500, true)]
    [Arguments(204, 0, true)]
    public async Task GetRealPingTime_ShouldKeepOnlySuccessfulUpstreamProbes(int first, int second, bool success)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var ct = cancellation.Token;
        var config = CoreConfigTestFactory.CreateConfig();
        config.SpeedTestItem.UseUpstreamRealPing = true;
        config.SpeedTestItem.SpeedPingTestUrl = $"http://{listener.LocalEndpoint}/";
        var savedConfig = AppManager.Instance.Config;
        try
        {
            CoreConfigTestFactory.BindAppManagerConfig(config);
            var probe = ConnectionHandler.GetRealPingTime(null, ct);
            foreach (var status in new[] { first, second })
            {
                using var client = await listener.AcceptTcpClientAsync(ct);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
                await Task.Delay(10, ct);
                // A malformed status line simulates a transport failure without a retry.
                var response = status == 0 ? "invalid\r\n\r\n"
                    : $"HTTP/1.1 {status} Test\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
            }

            var elapsed = await probe;
            if (success)
            {
                await (elapsed > 0).Should().BeTrue();
            }
            else
            {
                await elapsed.Should().BeEqualTo(-1);
            }
        }
        finally
        {
            CoreConfigTestFactory.BindAppManagerConfig(savedConfig);
        }
    }

    [Test]
    [Arguments(EConfigType.Custom, false, false, "200 Connection established", true)]
    [Arguments(EConfigType.Custom, false, false, "407 Proxy Authentication Required", false)]
    [Arguments(EConfigType.Custom, false, false, "502 Bad Gateway", false)]
    [Arguments(EConfigType.Custom, false, false, "200 OK", false)]
    [Arguments(EConfigType.Custom, true, false, "200 Connection established", false)]
    [Arguments(EConfigType.Custom, false, true, "200 Connection established", false)]
    [Arguments(EConfigType.VMess, false, false, "200 Connection established", false)]
    public async Task SystemProxyProbe_OnlyStandaloneCustomAcceptsHttpConnect(
        EConfigType type, bool preSocks, bool tun, string status, bool expected)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.TunModeItem.EnableTun = tun;
        var node = CoreConfigTestFactory.CreateSocksNode(ECoreType.Xray);
        node.ConfigType = type;
        var main = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        var pre = preSocks ? CoreConfigTestFactory.CreateContext(config,
            CoreConfigTestFactory.CreateSocksNode(ECoreType.sing_box), ECoreType.sing_box) : null;
        var ready = await ProbeHttpOnlyAsync(CoreManager.AllowHttpProxyProbe(main, pre), TimeSpan.FromSeconds(1), status);
        await ready.Should().BeEqualTo(expected);
    }

    [Test]
    [Arguments(false, 521)]
    [Arguments(true, 1000)]
    public async Task CustomHttpProxy_ShouldAllowDelayedConnect(bool manual, int delayMs)
    {
        var timeout = CoreManager.SystemProxyTimeout(manual, allowHttp: true);
        var ready = await ProbeHttpOnlyAsync(true, timeout ?? TimeSpan.FromSeconds(3), "200 Connection established", delayMs);
        await ready.Should().BeTrue();
    }

    [Test]
    public async Task CustomHttpProxy_ShouldRespectShorterOverallBudget()
    {
        var ready = await ProbeHttpOnlyAsync(true, TimeSpan.FromMilliseconds(650), "200 Connection established", 1000);
        await ready.Should().BeFalse();
    }

    private static async Task<bool> ProbeHttpOnlyAsync(bool allowHttp, TimeSpan timeout, string status, int delayMs = 0)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var ct = cancellation.Token;
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var probe = CoreManager.WaitForProxyPort(port, timeout, () => true, allowHttp);

        // An HTTP-only inbound rejects binary greetings.
        for (var i = 0; i < 2; i++)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = client.GetStream();
            var prefix = new byte[3];
            await stream.ReadExactlyAsync(prefix, ct);
            if (prefix[0] == 5)
            {
                continue;
            }
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var request = Encoding.ASCII.GetString(prefix) + await reader.ReadLineAsync(ct);
            await request.Should().BeEqualTo($"CONNECT 127.0.0.1:{port} HTTP/1.1");
            while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
            await Task.Delay(delayMs, ct);
            if (!probe.IsCompleted && !client.Client.Poll(0, SelectMode.SelectRead))
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n\r\n"), ct);
            }
            break;
        }
        return await probe.WaitAsync(ct);
    }

    [Test]
    public async Task CustomProxyProbe_ShouldRejectStoppedCoreAndClosedPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        var timeout = TimeSpan.FromMilliseconds(500);
        await (await CoreManager.WaitForProxyPort(port, timeout, () => true, allowHttp: true)).Should().BeFalse();
        socket.Listen();
        await (await CoreManager.WaitForProxyPort(port, timeout, () => false, allowHttp: true)).Should().BeFalse();
        await socket.Poll(0, SelectMode.SelectRead).Should().BeFalse();
    }

    [Test]
    [Arguments(0x00, true)]
    [Arguments(0xff, false)]
    public async Task WaitForProxyPort_ShouldRequireNoAuthSocks5Reply(int method, bool expected)
    {
        await (await ProbeSocksAsync(method)).Should().BeEqualTo(expected);
    }

    private static async Task<bool> ProbeSocksAsync(int method)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var probe = CoreManager.WaitForProxyPort(((IPEndPoint)listener.LocalEndpoint).Port,
            TimeSpan.FromSeconds(1), coreRunning: () => true);
        using var client = await listener.AcceptTcpClientAsync(cancellation.Token);
        using var stream = client.GetStream();
        var greeting = new byte[3];
        await stream.ReadExactlyAsync(greeting, cancellation.Token);
        if (method >= 0)
        {
            await stream.WriteAsync(new byte[] { 0x05, (byte)method }, cancellation.Token);
        }
        return await probe;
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
