namespace ServiceLib.Manager;

/// <summary>
/// Core process processing class
/// </summary>
public class CoreManager
{
    private static readonly Lazy<CoreManager> _instance = new(() => new());
    public static CoreManager Instance => _instance.Value;
    private Config _config;

    [SupportedOSPlatform("windows")]
    private WindowsJobService? _processJob;

    private ProcessService? _processService;
    private ProcessService? _processPreService;
    private bool _linuxSudo = false;
    private Func<bool, string, Task>? _updateFunc;
    private const string _tag = "CoreHandler";

    public async Task Init(Config config, Func<bool, string, Task> updateFunc)
    {
        _config = config;
        _updateFunc = updateFunc;

        //Copy the bin folder to the storage location (for init)
        if (Environment.GetEnvironmentVariable(Global.LocalAppData) == "1")
        {
            var fromPath = Utils.GetBaseDirectory("bin");
            var toPath = Utils.GetBinPath("");
            if (fromPath != toPath)
            {
                FileUtils.CopyDirectory(fromPath, toPath, true, false);
            }
        }

        if (Utils.IsNonWindows())
        {
            var coreInfo = CoreInfoManager.Instance.GetCoreInfo();
            foreach (var it in coreInfo)
            {
                if (it.CoreType == ECoreType.v2rayN)
                {
                    if (Utils.UpgradeAppExists(out var upgradeFileName))
                    {
                        await Utils.SetLinuxChmod(upgradeFileName);
                    }
                    continue;
                }

                foreach (var name in it.CoreExes)
                {
                    var exe = Utils.GetBinPath(Utils.GetExeName(name), it.CoreType.ToString());
                    if (File.Exists(exe))
                    {
                        await Utils.SetLinuxChmod(exe);
                    }
                }
            }
        }
    }

    /// <param name="mainContext">Resolved main context (with pre-socks ports already merged if applicable).</param>
    /// <param name="preContext">Optional pre-socks context passed to <see cref="CoreStartPreService"/>.</param>
    public bool HasRunningCore => _processService is { HasExited: false };

    internal enum LoadResult { NoChange, Started, TunStartFailed }

    internal async Task<LoadResult> LoadCore(CoreConfigContext? mainContext, CoreConfigContext? preContext)
    {
        if (mainContext == null)
        {
            await UpdateFunc(false, ResUI.CheckServerSettings);
            return LoadResult.NoChange;
        }

        (mainContext, preContext) = await ResolveRussianRoutingAsync(mainContext, preContext, HasRunningCore, async warning =>
        {
            await UpdateFunc(false, warning);
            NoticeManager.Instance.Enqueue(warning);
        });

        var node = mainContext.Node;
        var fileName = Utils.GetBinConfigPath(Global.CoreConfigFileName);
        var result = await CoreConfigHandler.GenerateClientConfig(mainContext, fileName);
        if (result.Success != true)
        {
            await UpdateFunc(true, result.Msg);
            return LoadResult.NoChange;
        }

        await UpdateFunc(false, $"{node.GetSummary()}");
        await UpdateFunc(false, $"{Utils.GetRuntimeInfo()}");
        await UpdateFunc(false, string.Format(ResUI.StartService, DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss")));
        await CoreStop();
        await Task.Delay(100);

        if (Utils.IsWindows() && (mainContext?.IsTunEnabled == true || preContext?.IsTunEnabled == true))
        {
            await Task.Delay(100);
            await WindowsUtils.RemoveTunDevice();
        }

        await CoreStart(mainContext);
        if (preContext is { IsTunEnabled: true }
            && !await WaitForProxyPort(preContext.Node.Port, coreRunning: () => HasRunningCore))
        {
            const string message = "TUN не включён: локальный прокси SOCKS5 не ответил.";
            await UpdateFunc(false, message);
            NoticeManager.Instance.Enqueue(message);
            AppManager.Instance.RunningCoreType = mainContext.RunCoreType;
            AppEvents.RussianRulesCacheChanged.Publish();
            return LoadResult.TunStartFailed;
        }
        await CoreStartPreService(preContext);
        if (preContext is { IsTunEnabled: true } && _processPreService is not { HasExited: false })
        {
            const string message = "TUN не включён: не удалось запустить ядро sing-box.";
            await UpdateFunc(false, message);
            NoticeManager.Instance.Enqueue(message);
            AppManager.Instance.RunningCoreType = mainContext.RunCoreType;
            AppEvents.RussianRulesCacheChanged.Publish();
            return LoadResult.TunStartFailed;
        }

        AppManager.Instance.RunningCoreType = preContext?.RunCoreType ?? mainContext.RunCoreType;
        AppEvents.RussianRulesCacheChanged.Publish();

        if (_processService != null)
        {
            await UpdateFunc(true, $"{node.GetSummary()}");
        }
        return LoadResult.Started;
    }

    internal static async Task<(CoreConfigContext Main, CoreConfigContext? Pre)> ResolveRussianRoutingAsync(
        CoreConfigContext main, CoreConfigContext? pre, bool proxyAvailable, Func<string, Task> warn)
    {
        if (await PrepareRussianRulesAsync(main, proxyAvailable) && (pre == null || await PrepareRussianRulesAsync(pre, proxyAvailable)))
        {
            return (main, pre);
        }

        var fallback = RussianRoutingPresets.Fallback();
        await warn($"«{main.RoutingItem?.Remarks ?? pre?.RoutingItem?.Remarks}» не применён: правила RUv1 недоступны. Используется штатная маршрутизация.");
        // Both cores use the same routing for this run. Keep the saved selection.
        return (main with { RoutingItem = fallback }, pre == null ? null : pre with { RoutingItem = fallback });
    }

    private static async Task<bool> PrepareRussianRulesAsync(CoreConfigContext context, bool proxyAvailable)
    {
        if (context.Node.ConfigType == EConfigType.Custom || !RussianRulesCache.IsRussianPreset(context.RoutingItem))
        {
            return true;
        }

        try
        {
            var settings = context.AppConfig;
            if (context.RunCoreType == ECoreType.sing_box)
            {
                var draft = await CoreConfigHandler.GenerateClientConfig(context, null);
                var config = draft.Success ? JsonUtils.Deserialize<SingboxConfig>(draft.Data?.ToString()) : null;
                var missing = (config?.route?.rule_set ?? [])
                    .Where(rule => rule.type == "remote" && rule.http_client == Global.SingboxSrsDownloadHttpClientTag)
                    .Select(rule => rule.tag).Where(RussianRulesCache.IsGeoTag).OfType<string>().ToArray();
                if (settings.ConstItem.EnableRussianRulesCache && missing.Length > 0)
                {
                    missing = await RussianRulesCache.EnsureAsync(settings, missing, null, proxyAvailable, allowDirect: !proxyAvailable);
                    AppEvents.RussianRulesCacheChanged.Publish();
                }
                if (config != null && missing.Length == 0)
                {
                    return true;
                }
            }
            else if (await RussianGeoData.EnsureAsync(settings, RussianRulesCache.GetPresetTags(context.RoutingItem!), proxyAvailable))
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("RUv1", ex);
        }

        return false;
    }

    public async Task<ProcessService?> LoadCoreConfigSpeedtest(List<ServerTestItem> selecteds)
    {
        foreach (var item in selecteds)
        {
            item.AllowTest = false;
            item.Port = item.Profile.Port;
        }
        var coreType = selecteds.FirstOrDefault()?.CoreType == ECoreType.sing_box ? ECoreType.sing_box : ECoreType.Xray;
        var fileName = string.Format(Global.CoreSpeedtestConfigFileName, Utils.GetGuid(false));
        var configPath = Utils.GetBinConfigPath(fileName);
        var result = await CoreConfigHandler.GenerateClientSpeedtestConfig(_config, configPath, selecteds, coreType);
        await UpdateFunc(false, result.Msg);
        if (result.Success != true || !selecteds.Any(item => item.AllowTest))
        {
            return null;
        }

        await UpdateFunc(false, string.Format(ResUI.StartService, DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss")));
        await UpdateFunc(false, configPath);

        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);
        return await RunProcess(coreInfo, fileName, true, false);
    }

    public async Task<ProcessService?> LoadCoreConfigSpeedtest(ServerTestItem testItem)
    {
        var node = await AppManager.Instance.GetProfileItem(testItem.IndexId);
        if (node is null)
        {
            return null;
        }

        var fileName = string.Format(Global.CoreSpeedtestConfigFileName, Utils.GetGuid(false));
        var configPath = Utils.GetBinConfigPath(fileName);
        var (context, _) = await CoreConfigContextBuilder.Build(_config, node);
        var result = await CoreConfigHandler.GenerateClientSpeedtestConfig(_config, context, testItem, configPath);
        if (result.Success != true)
        {
            return null;
        }

        var coreType = context.RunCoreType;
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);
        testItem.AllowTest = true;
        return await RunProcess(coreInfo, fileName, true, false);
    }

    public async Task CoreStop()
    {
        try
        {
            if (_processPreService != null)
            {
                await _processPreService.StopAsync();
                _processPreService.Dispose();
                _processPreService = null;
            }

            if (_linuxSudo)
            {
                await CoreAdminManager.Instance.KillProcessAsLinuxSudo();
                _linuxSudo = false;
            }

            if (_processService != null)
            {
                await _processService.StopAsync();
                _processService.Dispose();
                _processService = null;
            }

        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    #region Private

    private async Task CoreStart(CoreConfigContext context)
    {
        var node = context.Node;
        var coreType = AppManager.Instance.GetCoreType(node, node.ConfigType);
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);

        var displayLog = node.ConfigType != EConfigType.Custom || node.DisplayLog;
        var proc = await RunProcess(coreInfo, Global.CoreConfigFileName, displayLog, true, context.IsTunEnabled);
        if (proc is null)
        {
            return;
        }
        _processService = proc;
    }

    private async Task CoreStartPreService(CoreConfigContext? preContext)
    {
        if (_processService is { HasExited: false } && preContext != null)
        {
            var preCoreType = preContext?.Node?.CoreType ?? ECoreType.sing_box;
            var fileName = Utils.GetBinConfigPath(Global.CorePreConfigFileName);
            var result = await CoreConfigHandler.GenerateClientConfig(preContext, fileName);
            if (result.Success)
            {
                var coreInfo = CoreInfoManager.Instance.GetCoreInfo(preCoreType);
                var proc = await RunProcess(coreInfo, Global.CorePreConfigFileName, true, true, preContext.IsTunEnabled);
                if (proc is null)
                {
                    return;
                }
                _processPreService = proc;
            }
        }
    }

    private async Task UpdateFunc(bool notify, string msg)
    {
        await _updateFunc?.Invoke(notify, msg);
    }

    internal static async Task<bool> WaitForProxyPort(
        int port, TimeSpan? timeout = null, Func<bool>? coreRunning = null)
    {
        // Loading large Geo databases from disk can take longer than a local HTTP probe.
        using var rootCts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(35));
        var rootToken = rootCts.Token;

        // SOCKS5 client greeting: VER=5, NMETHODS=1, METHOD=0x00 (no auth)
        ReadOnlyMemory<byte> greeting = new byte[] { 0x05, 0x01, 0x00 };
        var buf = new byte[2];

        while (!rootToken.IsCancellationRequested)
        {
            try
            {
                if (coreRunning?.Invoke() == false)
                {
                    return false;
                }
            }
            catch (InvalidOperationException)
            {
                // The core can be disposed during shutdown.
                return false;
            }
            using var tcp = new TcpClient();
            using var attemptCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(rootToken, attemptCts.Token);
            var linkedToken = linkedCts.Token;
            try
            {
                await tcp.ConnectAsync(Global.Loopback, port, linkedToken);
                var stream = tcp.GetStream();

                await stream.WriteAsync(greeting, linkedToken);

                await stream.ReadExactlyAsync(buf, linkedToken);

                // Server selection: VER=5, METHOD=0x00 — proxy is fully ready
                if (buf[0] == 0x05 && buf[1] == 0x00)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException)
            {
                // The process may still be starting.
            }
            if (!rootToken.IsCancellationRequested)
            {
                await Task.Delay(100);
            }
        }
        Logging.SaveLog($"WaitForProxyPort Timeout waiting for proxy port {port} to be ready.");
        return false;
    }

    #endregion Private

    #region Process

    /// <summary>
    ///     Decides whether a core launch must be elevated on non-Windows platforms.
    ///     The TUN state comes from the immutable <see cref="CoreConfigContext" /> snapshot that
    ///     generated the config, never from the live mutable config: the generated config and the
    ///     launch mode must always agree, even if TUN is toggled while a reload is in flight.
    /// </summary>
    public static bool ShouldRunAsSudo(bool isTunLaunch, ECoreType? coreType, bool isNonWindows)
    {
        return isTunLaunch
            && coreType is ECoreType.sing_box or ECoreType.mihomo or ECoreType.Xray
            && isNonWindows;
    }

    private async Task<ProcessService?> RunProcess(CoreInfo? coreInfo, string configPath, bool displayLog, bool mayNeedSudo, bool isTunLaunch = false)
    {
        var fileName = CoreInfoManager.Instance.GetCoreExecFile(coreInfo, out var msg);
        if (fileName.IsNullOrEmpty())
        {
            await UpdateFunc(false, msg);
            return null;
        }

        try
        {
            if (mayNeedSudo
                && ShouldRunAsSudo(isTunLaunch, coreInfo.CoreType, Utils.IsNonWindows()))
            {
                _linuxSudo = true;
                await CoreAdminManager.Instance.Init(_config, _updateFunc);
                return await CoreAdminManager.Instance.RunProcessAsLinuxSudo(fileName, coreInfo, configPath);
            }

            return await RunProcessNormal(fileName, coreInfo, configPath, displayLog);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(mayNeedSudo, ex.Message);
            return null;
        }
    }

    private async Task<ProcessService?> RunProcessNormal(string fileName, CoreInfo? coreInfo, string configPath, bool displayLog)
    {
        var environmentVars = new Dictionary<string, string>();
        foreach (var kv in coreInfo.Environment)
        {
            environmentVars[kv.Key] = string.Format(kv.Value, coreInfo.AbsolutePath ? Utils.GetBinConfigPath(configPath).AppendQuotes() : configPath);
        }

        var procService = new ProcessService(
            fileName: fileName,
            arguments: string.Format(coreInfo.Arguments, coreInfo.AbsolutePath ? Utils.GetBinConfigPath(configPath).AppendQuotes() : configPath),
            workingDirectory: Utils.GetBinConfigPath(),
            displayLog: displayLog,
            redirectInput: false,
            environmentVars: environmentVars,
            updateFunc: _updateFunc
        );

        await procService.StartAsync();

        await Task.Delay(100);

        if (procService.HasExited)
        {
            procService.Dispose();
            throw new Exception(ResUI.FailedToRunCore);
        }
        AddProcessJob(procService.Handle);

        return procService;
    }

    private void AddProcessJob(nint processHandle)
    {
        if (Utils.IsWindows())
        {
            _processJob ??= new();
            try
            {
                _processJob?.AddProcess(processHandle);
            }
            catch { }
        }
    }

    #endregion Process
}
