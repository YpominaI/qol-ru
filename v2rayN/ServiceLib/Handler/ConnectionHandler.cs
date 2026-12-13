namespace ServiceLib.Handler;

public static class ConnectionHandler
{
    private static readonly string _tag = "ConnectionHandler";

    /// <summary>
    /// Runs ping and IP checks.
    /// </summary>
    public static async Task<AvailabilityCheckResult> RunAvailabilityCheck()
    {
        var time = await GetRealPingTimeInfo();
        var ip = time > 0 ? await GetIPInfo() : Global.None;

        return new AvailabilityCheckResult(time, ip);
    }

    /// <summary>
    /// Gets IP information using the default local proxy.
    /// </summary>
    private static async Task<string?> GetIPInfo()
    {
        var webProxy = await GetWebProxy();

        var ipInfo = await GetIPInfo(webProxy);
        return ipInfo?.ToString() ?? Global.None;
    }

    /// <summary>
    /// Measures real ping time using configured test URL.
    /// </summary>
    private static async Task<int> GetRealPingTimeInfo()
    {
        var responseTime = -1;
        try
        {
            var webProxy = await GetWebProxy();

            for (var i = 0; i < 2; i++)
            {
                responseTime = await GetRealPingTime(webProxy);
                if (responseTime > 0)
                {
                    break;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return -1;
        }
        return responseTime;
    }

    /// <summary>
    /// Creates local SOCKS proxy instance.
    /// </summary>
    private static async Task<WebProxy?> GetWebProxy()
    {
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        return new WebProxy($"socks5://{Global.Loopback}:{port}");
    }

    /// <summary>
    /// Measures response time by sending HTTP requests through proxy.
    /// </summary>
    public static async Task<int> GetRealPingTime(IWebProxy? webProxy, CancellationToken cancellationToken = default)
    {
        var settings = AppManager.Instance.Config.SpeedTestItem;
        using var client = new HttpClient(new SocketsHttpHandler
        {
            Proxy = webProxy,
            UseProxy = webProxy != null,
            ConnectTimeout = Global.LocalFetch,
        });
        if (settings.UseUpstreamRealPing)
        {
            return await ProbeUpstreamPingAsync(client, settings.SpeedPingTestUrl, cancellationToken);
        }

        var fallback = settings.EnableFallbackPingUrls
            ? (settings.FallbackPingUrls ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        // Bound the whole fallback sequence, even if every endpoint stalls.
        using var budget = new CancellationTokenSource(Global.LocalFetch + TimeSpan.FromSeconds(7));
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        foreach (var address in fallback.Prepend(settings.SpeedPingTestUrl).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (budget.IsCancellationRequested)
            {
                break;
            }
            if (!Uri.TryCreate(address, UriKind.Absolute, out var url)
                || url.Scheme is not ("http" or "https"))
            {
                continue;
            }

            var timeout = address == settings.SpeedPingTestUrl ? Global.LocalFetch : TimeSpan.FromSeconds(2);
            var responseTime = await ProbePingUrlAsync(client, url, timeout, probeCts.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (responseTime > 0)
            {
                return responseTime;
            }
        }
        return -1;
    }

    private static async Task<int> ProbeUpstreamPingAsync(HttpClient client, string address, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            return -1;
        }
        var best = int.MaxValue;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Global.LocalFetch);
            for (var i = 0; i < 2; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(100, timeout.Token);
                }
                var timer = Stopwatch.StartNew();
                using var response = await client.GetAsync(url, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    best = Math.Min(best, Math.Max(1, (int)timer.ElapsedMilliseconds));
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is (HttpRequestException or OperationCanceledException))
        {
            // A failed second request or expired probe budget does not invalidate the first sample.
        }
        return best == int.MaxValue ? -1 : best;
    }

    private static async Task<int> ProbePingUrlAsync(HttpClient client, Uri url, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            var timer = Stopwatch.StartNew();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return Math.Max(1, (int)timer.ElapsedMilliseconds);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
        }
        return -1;
    }

    /// <summary>
    /// Gets IP and country information through specified proxy.
    /// </summary>
    public static async Task<IpInfoResult?> GetIPInfo(IWebProxy? webProxy, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = AppManager.Instance.Config.SpeedTestItem.IPAPIUrl;
            if (url.IsNullOrEmpty())
            {
                return null;
            }

            var downloadHandle = new DownloadService();
            var result = await downloadHandle.TryDownloadString(url, webProxy, "", cancellationToken);
            if (result == null)
            {
                return null;
            }

            var ipInfo = JsonUtils.Deserialize<IPAPIInfo>(result);
            if (ipInfo == null)
            {
                return null;
            }

            var ip = ipInfo.ip ?? ipInfo.clientIp ?? ipInfo.ip_addr ?? ipInfo.query;
            var country = ipInfo.country_code ?? ipInfo.country ?? ipInfo.countryCode ?? ipInfo.location?.country_code ?? "unknown";

            return new IpInfoResult(country, ip);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
