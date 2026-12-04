using ServiceLib.UdpTest;

namespace ServiceLib.Services;

public class SpeedtestService(Config config, Func<SpeedTestResult, Task> updateFunc)
{
    private static readonly string _tag = "SpeedtestService";
    private const int ProxyTestPageLimit = 64;
    private const int ProxyTestParallelLimit = 32;
    private readonly Config? _config = config;
    private readonly Func<SpeedTestResult, Task>? _updateFunc = updateFunc;
    private readonly Lock _runLock = new();
    private readonly SemaphoreSlim _proxyTestGate = new(1, 1);
    private readonly List<CancellationTokenSource> _runCtsList = [];
    private readonly int _speedTestPageSize = config.SpeedTestItem.SpeedTestPageSize ?? Global.SpeedTestPageSize;
    private readonly TimeSpan _delayInterval = TimeSpan.FromSeconds(config.SpeedTestItem.SpeedTestDelayInterval ?? 1);

    public Task<IReadOnlyDictionary<string, int?>?> RunLoop(ESpeedActionType actionType, List<ProfileItem> selecteds,
        CancellationToken ct = default, Action<int, int>? reportProgress = null)
    {
        CancellationTokenSource runCts;

        lock (_runLock)
        {
            runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            _runCtsList.Add(runCts);
        }

        return RunLoopAsync(actionType, selecteds, runCts, reportProgress);
    }

    public void ExitLoop()
    {
        var counter = 0;
        List<CancellationTokenSource> listToCancel;

        lock (_runLock)
        {
            listToCancel = _runCtsList.ToList();
            counter = listToCancel.Count;
        }

        foreach (var cts in listToCancel)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignored
            }
        }

        if (counter > 0)
        {
            _ = UpdateFunc("", ResUI.SpeedtestingStop);
        }
    }

    private async Task<IReadOnlyDictionary<string, int?>?> RunLoopAsync(ESpeedActionType actionType, List<ProfileItem> selecteds,
        CancellationTokenSource runCts, Action<int, int>? reportProgress)
    {
        var acquired = false;
        try
        {
            if (actionType != ESpeedActionType.Tcping)
            {
                await _proxyTestGate.WaitAsync(runCts.Token);
                acquired = true;
            }
            return await RunAsync(actionType, selecteds, runCts.Token, reportProgress);
        }
        catch (OperationCanceledException) when (runCts.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            try
            {
                await ProfileExManager.Instance.SaveTo();
            }
            finally
            {
                if (acquired)
                {
                    _proxyTestGate.Release();
                }
                lock (_runLock)
                {
                    _runCtsList.Remove(runCts);
                }

                runCts.Dispose();
                await UpdateFunc("", ResUI.SpeedtestingCompleted);
            }
        }
    }

    private async Task<IReadOnlyDictionary<string, int?>?> RunAsync(ESpeedActionType actionType, List<ProfileItem> selecteds,
        CancellationToken ct, Action<int, int>? reportProgress)
    {
        var lstSelected = await GetTestItemsAsync(selecteds);
        var completedIds = new ConcurrentDictionary<string, int?>();
        var timer = Stopwatch.StartNew();
        var total = lstSelected.Count;
        var processed = new HashSet<int>();
        var progressLock = new Lock();
        var lastReportedAt = Environment.TickCount64;

        try
        {
            reportProgress?.Invoke(0, total);
            await SetTestResultAsync(lstSelected, actionType, ResUI.Speedtesting);
            if (total > 1 && actionType is ESpeedActionType.Speedtest or ESpeedActionType.Mixedtest)
            {
                NoticeManager.Instance.Enqueue(ResUI.SpeedtestingPressEscToExit);
            }
            switch (actionType)
            {
                case ESpeedActionType.Tcping:
                    await RunTcpingAsync(lstSelected, completedIds, Complete, ct);
                    break;

                case ESpeedActionType.Realping:
                    await RunProxyBatchesAsync(lstSelected, completedIds, RunRealPingAsync, Complete, ct);
                    break;

                case ESpeedActionType.UdpTest:
                    await RunProxyBatchesAsync(lstSelected, completedIds, RunUdpTestAsync, Complete, ct);
                    break;

                case ESpeedActionType.Speedtest:
                    await RunMixedTestAsync(lstSelected, completedIds, 1, Complete, ct);
                    break;

                case ESpeedActionType.Mixedtest:
                    await RunMixedTestAsync(lstSelected, completedIds, _config.SpeedTestItem.MixedConcurrencyCount,
                        Complete, ct);
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _ = UpdateFunc("", ResUI.SpeedtestingStop);
            await SetTestResultAsync(lstSelected.Where(it => !completedIds.ContainsKey(it.IndexId)).ToList(),
                actionType, ResUI.SpeedtestingSkip).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            _ = UpdateFunc("", ex.Message);
            return null;
        }
        finally
        {
            if (processed.Count != 0 && processed.Count != total)
            {
                reportProgress?.Invoke(processed.Count, total);
            }
            var measured = completedIds.Values.Count(delay => delay.HasValue);
            Logging.SaveLog($"{_tag}: {actionType}, {measured}/{lstSelected.Count} measured, {timer.Elapsed.TotalSeconds:F1} s.");
            if (_config.SpeedTestItem.RecordNodeCheckHistory)
            {
                var results = lstSelected.Select(item => (item.Profile, completedIds.GetValueOrDefault(item.IndexId)));
                var summaries = await NodeCheckHistoryManager.RecordRunAsync(results, _config.SpeedTestItem.NodeCheckRecentCount);
                if (_updateFunc != null)
                {
                    foreach (var (key, stats) in summaries)
                    {
                        await _updateFunc(new SpeedTestResult { NodeCheckKey = key, NodeChecks = stats });
                    }
                }
            }
        }
        return ct.IsCancellationRequested ? null : completedIds;

        void Complete(ServerTestItem item)
        {
            if (reportProgress == null)
            {
                return;
            }
            lock (progressLock)
            {
                if (!processed.Add(item.QueueNum))
                {
                    return;
                }
                var now = Environment.TickCount64;
                if (processed.Count == total || now - lastReportedAt >= 100)
                {
                    lastReportedAt = now;
                    reportProgress(processed.Count, total);
                }
            }
        }
    }

    private async Task<List<ServerTestItem>> GetTestItemsAsync(List<ProfileItem> selecteds)
    {
        var lstSelected = new List<ServerTestItem>(selecteds.Count);
        var ids = selecteds.Where(it => !it.IndexId.IsNullOrEmpty()
            && it.ConfigType != EConfigType.Custom
            && (it.ConfigType.IsComplexType() || it.Port > 0))
            .Select(it => it.IndexId)
            .ToList();
        var profileMap = await AppManager.Instance.GetProfileItemsByIndexIdsAsMap(ids);
        for (var i = 0; i < selecteds.Count; i++)
        {
            var it = selecteds[i];
            if (it.ConfigType == EConfigType.Custom)
            {
                continue;
            }

            if (!it.ConfigType.IsComplexType() && it.Port <= 0)
            {
                continue;
            }

            var profile = profileMap.GetValueOrDefault(it.IndexId, it);
            lstSelected.Add(new ServerTestItem()
            {
                IndexId = it.IndexId,
                Address = it.Address,
                Port = it.Port,
                ConfigType = it.ConfigType,
                QueueNum = i,
                Profile = profile,
                CoreType = AppManager.Instance.GetCoreType(profile, it.ConfigType),
            });
        }

        return lstSelected;
    }

    private async Task SetTestResultAsync(List<ServerTestItem> lstSelected, ESpeedActionType actionType, string message)
    {
        foreach (var it in lstSelected)
        {
            switch (actionType)
            {
                case ESpeedActionType.Tcping:
                case ESpeedActionType.Realping:
                case ESpeedActionType.UdpTest:
                    await UpdateFunc(it.IndexId, message, "");
                    break;

                case ESpeedActionType.Speedtest:
                    ProfileExManager.Instance.SetTestSpeed(it.IndexId, 0);
                    await UpdateFunc(it.IndexId, "", message);
                    break;

                case ESpeedActionType.Mixedtest:
                    ProfileExManager.Instance.SetTestSpeed(it.IndexId, 0);
                    await UpdateFunc(it.IndexId, message, message);
                    break;
            }
        }
    }

    private async Task RunTcpingAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, int?> completedIds, Action<ServerTestItem> complete, CancellationToken ct)
    {
        var pageSize = Math.Min(selecteds.Count, _speedTestPageSize);
        var lstBatch = GetTestBatchItem(selecteds, pageSize);

        for (var index = 0; index < lstBatch.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            if (index > 0)
            {
                await Task.Delay(_delayInterval, ct);
            }
            var lst = lstBatch[index];

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = lst.Count,
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(lst, parallelOptions, async (item, innerCt) =>
            {
                try
                {
                    int responseTime;
                    try
                    {
                        responseTime = await GetTcpingTime(item.Address, item.Port, innerCt);
                    }
                    catch (SocketException)
                    {
                        responseTime = -1;
                    }
                    await UpdateMeasuredDelayAsync(item, responseTime, completedIds, innerCt);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
                if (!innerCt.IsCancellationRequested)
                {
                    complete(item);
                }
            });
        }
    }

    private async Task RunProxyBatchesAsync(List<ServerTestItem> selecteds, ConcurrentDictionary<string, int?> completedIds,
        Func<List<ServerTestItem>, ConcurrentDictionary<string, int?>, Action<ServerTestItem>, CancellationToken, Task<bool>> runBatch,
        Action<ServerTestItem> complete, CancellationToken ct)
    {
        var available = new List<ServerTestItem>();
        foreach (var group in selecteds.GroupBy(item => item.CoreType))
        {
            ct.ThrowIfCancellationRequested();
            var core = CoreInfoManager.Instance.GetCoreInfo(group.Key);
            var corePath = CoreInfoManager.Instance.GetCoreExecFile(core, out var error);
            if (corePath.IsNotEmpty())
            {
                var rejected = group.Key == ECoreType.Xray
                    ? await XrayBatchPreflight.GetRejectedAsync(group, corePath, core!.VersionArg, ct)
                    : [];
                available.AddRange(group.Where(item => !rejected.Contains(item)));
                if (rejected.Count > 0)
                {
                    Logging.SaveLog($"{_tag}: skipped {rejected.Count} unencrypted VLESS profiles refused by Xray's transport security policy.");
                }
                foreach (var item in rejected)
                {
                    ct.ThrowIfCancellationRequested();
                    await UpdateFunc(item.IndexId, ResUI.SpeedtestingSkip);
                    completedIds.TryAdd(item.IndexId, null);
                    complete(item);
                }
                continue;
            }
            await UpdateFunc("", error);
            foreach (var item in group)
            {
                await UpdateFunc(item.IndexId, ResUI.FailedToRunCore);
                complete(item);
            }
        }

        var batches = GetTestBatchItem(available, Math.Min(_speedTestPageSize, ProxyTestPageLimit));
        for (var index = 0; index < batches.Count; index++)
        {
            if (index > 0)
            {
                await Task.Delay(_delayInterval, ct);
            }
            await RunWithIsolationAsync(batches[index]);
        }

        async Task RunWithIsolationAsync(List<ServerTestItem> batch)
        {
            ct.ThrowIfCancellationRequested();
            if (await runBatch(batch, completedIds, complete, ct))
            {
                foreach (var item in batch)
                {
                    complete(item);
                }
                return;
            }

            var pending = batch.Where(item => !completedIds.ContainsKey(item.IndexId)).ToList();
            if (pending.Count == 0)
            {
                return;
            }
            if (batch.Count == 1)
            {
                await UpdateFunc(pending[0].IndexId, ResUI.FailedToRunCore);
                complete(pending[0]);
                return;
            }

            // A rejected outbound can prevent the entire core from starting. Retry only the unmeasured profiles.
            Logging.SaveLog($"{_tag}: retrying {pending.Count} unmeasured profiles in smaller batches.");
            foreach (var part in pending.Chunk((pending.Count + 1) / 2))
            {
                await RunWithIsolationAsync(part.ToList());
            }
        }
    }

    private async Task<bool> RunRealPingAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, int?> completedIds, Action<ServerTestItem> complete, CancellationToken ct)
    {
        ProcessService processService = null;
        try
        {
            processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(selecteds);
            if (processService is null)
            {
                return false;
            }
            if (!await WaitForTestCoreAsync(processService, selecteds, ct))
            {
                return false;
            }

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(selecteds.Count, ProxyTestParallelLimit),
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
            {
                if (!it.AllowTest)
                {
                    await UpdateFunc(it.IndexId, ResUI.SpeedtestingSkip);
                    completedIds.TryAdd(it.IndexId, null);
                    complete(it);
                    return;
                }

                try
                {
                    await DoRealPing(it, processService, completedIds, innerCt);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
                if (completedIds.ContainsKey(it.IndexId))
                {
                    complete(it);
                }
            });
            return !processService.HasExited || selecteds.All(it => completedIds.ContainsKey(it.IndexId));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return false;
        }
        finally
        {
            if (processService != null)
            {
                await processService.StopAsync();
                processService.Dispose();
            }
        }
    }

    private async Task<bool> RunUdpTestAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, int?> completedIds, Action<ServerTestItem> complete, CancellationToken ct)
    {
        ProcessService processService = null;
        try
        {
            processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(selecteds);
            if (processService is null)
            {
                return false;
            }
            if (!await WaitForTestCoreAsync(processService, selecteds, ct))
            {
                return false;
            }

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(selecteds.Count, ProxyTestParallelLimit),
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
            {
                if (!it.AllowTest)
                {
                    await UpdateFunc(it.IndexId, ResUI.SpeedtestingSkip);
                    completedIds.TryAdd(it.IndexId, null);
                    complete(it);
                    return;
                }

                try
                {
                    await DoUdpTest(it, processService, completedIds, innerCt);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
                if (completedIds.ContainsKey(it.IndexId))
                {
                    complete(it);
                }
            });
            return !processService.HasExited || selecteds.All(it => completedIds.ContainsKey(it.IndexId));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return false;
        }
        finally
        {
            if (processService != null)
            {
                await processService.StopAsync();
                processService.Dispose();
            }
        }
    }

    private async Task RunMixedTestAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, int?> completedIds, int concurrencyCount, Action<ServerTestItem> complete,
        CancellationToken ct)
    {
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, concurrencyCount),
            CancellationToken = ct,
        };

        await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
        {
            innerCt.ThrowIfCancellationRequested();

            ProcessService processService = null;
            try
            {
                processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(it);
                if (processService is null || !await WaitForTestCoreAsync(processService, [it], innerCt))
                {
                    await UpdateFunc(it.IndexId, ResUI.FailedToRunCore, ResUI.SpeedtestingSkip);
                    return;
                }

                var delay = await DoRealPing(it, processService, completedIds, innerCt);
                if (delay > 0)
                {
                    await DoSpeedTest(it, innerCt);
                }
                else
                {
                    await UpdateFunc(it.IndexId, "", ResUI.SpeedtestingSkip);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logging.SaveLog(_tag, ex);
            }
            finally
            {
                if (!innerCt.IsCancellationRequested)
                {
                    complete(it);
                }
                if (processService != null)
                {
                    await processService.StopAsync();
                    processService.Dispose();
                }
            }
        });
    }

    private async Task<int> DoRealPing(ServerTestItem it, ProcessService process,
        ConcurrentDictionary<string, int?> completedIds, CancellationToken ct = default)
    {
        var webProxy = new WebProxy($"socks5://{Global.Loopback}:{it.Port}");
        var responseTime = await ConnectionHandler.GetRealPingTime(webProxy, ct);

        if (responseTime < 0 && process.HasExited)
        {
            await UpdateFunc(it.IndexId, ResUI.FailedToRunCore);
            return -1;
        }
        await UpdateMeasuredDelayAsync(it, responseTime, completedIds, ct);

        if (!_config.UiItem.HideColumnIpInfo && responseTime > 0)
        {
            using var ipCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ipCts.CancelAfter(TimeSpan.FromSeconds(2));
            IpInfoResult? ipInfo;
            try
            {
                ipInfo = await ConnectionHandler.GetIPInfo(webProxy, ipCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                ipInfo = null;
            }
            var ipStr = ipInfo?.ToString() ?? Global.None;
            ProfileExManager.Instance.SetTestIpInfo(it.IndexId, ipStr);
            await UpdateIpInfoFunc(it.IndexId, ipStr);
        }
        else
        {
            await UpdateIpInfoFunc(it.IndexId, ResUI.SpeedtestingSkip);
        }

        return responseTime;
    }

    private async Task DoSpeedTest(ServerTestItem it, CancellationToken ct)
    {
        await UpdateFunc(it.IndexId, "", ResUI.Speedtesting);

        var webProxy = new WebProxy($"socks5://{Global.Loopback}:{it.Port}");
        var url = _config.SpeedTestItem.SpeedTestUrl;
        var timeout = _config.SpeedTestItem.SpeedTestTimeout;
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var linkedCt = linkedCts.Token;
        decimal speed = 0;
        try
        {
            await DownloaderHelper.Instance.DownloadDataAsync4Speed(webProxy, url, async value =>
            {
                ct.ThrowIfCancellationRequested();
                speed = value;
                await UpdateFunc(it.IndexId, "", value.ToString("F2"));
            }, linkedCt);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            if (speed == 0)
            {
                await UpdateFunc(it.IndexId, "", $"{ResUI.TbSettingsSpeedTestTimeout}: {timeout} s");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await UpdateFunc(it.IndexId, "", ResUI.SpeedtestingSkip);
            throw;
        }
        catch (InvalidDataException ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(it.IndexId, "", ResUI.SpeedTestInvalidFile);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(it.IndexId, "", ResUI.SpeedTestDownloadFailed);
            return;
        }
        ct.ThrowIfCancellationRequested();
        if (speed > 0)
        {
            ProfileExManager.Instance.SetTestSpeed(it.IndexId, speed);
        }
    }

    private static async Task<bool> WaitForTestCoreAsync(ProcessService process, List<ServerTestItem> selecteds, CancellationToken ct)
    {
        var item = selecteds.FirstOrDefault(it => it.AllowTest);
        if (item == null)
        {
            return true;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Global.LocalFetch);
        try
        {
            while (!process.HasExited)
            {
                using var tcp = new TcpClient();
                try
                {
                    await tcp.ConnectAsync(IPAddress.Loopback, item.Port, timeout.Token);
                    return !process.HasExited;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
                {
                    await Task.Delay(50, timeout.Token);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        Logging.SaveLog($"{_tag}: test core did not open port {item.Port} ({selecteds.Count} profiles).");
        return false;
    }

    private async Task<int> DoUdpTest(ServerTestItem it, ProcessService process,
        ConcurrentDictionary<string, int?> completedIds, CancellationToken ct = default)
    {
        var udpService = UdpTestService.CreateFromTarget(_config?.SpeedTestItem.UdpTestTarget, out var udpTestUrl);
        int responseTime;
        try
        {
            responseTime = (int)(await udpService.SendUdpRequestAsync(udpTestUrl, it.Port, ct)).TotalMilliseconds;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Logging.SaveLog(_tag, ex);
            responseTime = -1;
        }

        if (responseTime < 0 && process.HasExited)
        {
            await UpdateFunc(it.IndexId, ResUI.FailedToRunCore);
            return -1;
        }
        await UpdateMeasuredDelayAsync(it, responseTime, completedIds, ct);
        return responseTime;
    }

    private async Task UpdateMeasuredDelayAsync(ServerTestItem item, int delay,
        ConcurrentDictionary<string, int?> completedIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        completedIds[item.IndexId] = delay;
        ProfileExManager.Instance.SetTestDelay(item.IndexId, delay);
        if (_updateFunc != null)
        {
            await _updateFunc(new SpeedTestResult
            {
                IndexId = item.IndexId,
                Delay = delay.ToString(),
            });
        }
    }

    private async Task<int> GetTcpingTime(string? url, int port, CancellationToken ct = default)
    {
        var responseTime = -1;

        if (url.IsNullOrEmpty() || port <= 0)
        {
            return responseTime;
        }

        if (!IPAddress.TryParse(url, out var ipAddress))
        {
            var ipHostInfo = await Dns.GetHostEntryAsync(url, ct);
            ipAddress = ipHostInfo.AddressList.First();
        }

        IPEndPoint endPoint = new(ipAddress, port);
        using Socket clientSocket = new(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

        var timer = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            await clientSocket.ConnectAsync(endPoint, linkedCts.Token).ConfigureAwait(false);
            responseTime = Math.Max(1, (int)timer.ElapsedMilliseconds);
        }
        catch
        {
            // Ignore
        }
        finally
        {
            timer.Stop();
        }
        return responseTime;
    }

    private List<List<ServerTestItem>> GetTestBatchItem(List<ServerTestItem> lstSelected, int pageSize)
    {
        List<List<ServerTestItem>> lstTest = [];
        if (lstSelected.Count == 0)
        {
            return lstTest;
        }

        pageSize = Math.Max(pageSize, 1);
        var lst1 = lstSelected.Where(t => t.CoreType == ECoreType.Xray).ToList();
        var lst2 = lstSelected.Where(t => t.CoreType == ECoreType.sing_box).ToList();

        for (var num = 0; num < (int)Math.Ceiling(lst1.Count * 1.0 / pageSize); num++)
        {
            lstTest.Add(lst1.Skip(num * pageSize).Take(pageSize).ToList());
        }
        for (var num = 0; num < (int)Math.Ceiling(lst2.Count * 1.0 / pageSize); num++)
        {
            lstTest.Add(lst2.Skip(num * pageSize).Take(pageSize).ToList());
        }

        return lstTest;
    }

    private async Task UpdateFunc(string indexId, string delay, string speed = "")
    {
        await _updateFunc?.Invoke(new() { IndexId = indexId, Delay = delay, Speed = speed });
        if (indexId.IsNotEmpty() && speed.IsNotEmpty())
        {
            ProfileExManager.Instance.SetTestMessage(indexId, speed);
        }
    }

    private async Task UpdateIpInfoFunc(string indexId, string ip)
    {
        await _updateFunc?.Invoke(new() { IndexId = indexId, IpInfo = ip });
    }
}
