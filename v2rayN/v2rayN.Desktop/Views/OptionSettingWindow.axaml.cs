using Avalonia.Platform.Storage;
using ServiceLib.Services;
using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class OptionSettingWindow : WindowBase<OptionSettingViewModel>
{
    private static Config _config;
    private bool _loadingZapretAdapters;
    private bool _changingZapretServiceBinding;

    public OptionSettingWindow()
    {
        InitializeComponent();

        Loaded += Window_Loaded;
        settingsTabs.SelectionChanged += SettingsTabs_SelectionChanged;
        cmbZapretInterface.SelectionChanged += (_, _) =>
        {
            btnZapretStrategy.IsEnabled = cmbZapretInterface.SelectedItem != null;
            UpdateZapretServiceButtons();
        };
        btnCancel.Click += (s, e) => Close();
        _config = AppManager.Instance.Config;

        clbdestOverride.SelectionChanged += ClbdestOverride_SelectionChanged;
        btnBrowseCustomSystemProxyPacPath.Click += BtnBrowseCustomSystemProxyPacPath_Click;
        btnBrowseCustomSystemProxyScriptPath.Click += BtnBrowseCustomSystemProxyScriptPath_Click;

        clbdestOverride.ItemsSource = Global.destOverrideProtocols;
        _config.Inbound.First().DestOverride?.ForEach(it =>
        {
            clbdestOverride.SelectedItems.Add(it);
        });

        cmbsystemProxyAdvancedProtocol.ItemsSource = Global.IEProxyProtocols;
        cmbloglevel.ItemsSource = Global.LogLevels;
        cmbdefFingerprint.ItemsSource = Global.Fingerprints;
        cmbdefUserAgent.ItemsSource = Global.UserAgent;
        cmbmux4SboxProtocol.ItemsSource = Global.SingboxMuxs;
        cmbmux4RayXudpProxyUDP443.ItemsSource = new[] { "reject", "skip" };
        cmbMtu.ItemsSource = Global.TunMtus;
        cmbStack.ItemsSource = Global.TunStacks;
        cmbIcmpRoutingPolicy.ItemsSource = Global.TunIcmpRoutingPolicies;
        cmbIpv4Address.ItemsSource = Global.TunIPv4Address;
        cmbIpv6Address.ItemsSource = Global.TunIPv6Address;
        cmbFragmentPackets.ItemsSource = Global.FragmentPacketsOptions;

        cmbCoreType1.ItemsSource = Global.CoreTypes;
        cmbCoreType2.ItemsSource = Global.CoreTypes;
        cmbCoreType3.ItemsSource = Global.CoreTypes;
        cmbCoreType4.ItemsSource = Global.CoreTypes;
        cmbCoreType5.ItemsSource = Global.CoreTypes;
        cmbCoreType6.ItemsSource = Global.CoreTypes;
        cmbCoreType7.ItemsSource = Global.CoreTypes;
        cmbCoreType9.ItemsSource = Global.CoreTypes;
        cmbCoreType14.ItemsSource = Global.CoreTypes;

        cmbMixedConcurrencyCount.ItemsSource = Enumerable.Range(Global.SpeedTestConcurrencyCountMin, 20).ToList();
        cmbSpeedTestTimeout.ItemsSource = Enumerable.Range(2, 5).Select(i => i * 5).ToList();
        cmbSpeedTestUrl.ItemsSource = Global.SpeedTestUrls;
        cmbSpeedPingTestUrl.ItemsSource = Global.SpeedPingTestUrls;
        cmbUdpTestTarget.ItemsSource = Global.UdpTestTargets;
        cmbSubConvertUrl.ItemsSource = Global.SubConvertUrls;
        cmbGetFilesSourceUrl.ItemsSource = Global.GeoFilesSources;
        cmbSrsFilesSourceUrl.ItemsSource = Global.SingboxRulesetSources;
        cmbRoutingRulesSourceUrl.ItemsSource = Global.RoutingRulesSources;
        cmbIPAPIUrl.ItemsSource = Global.IPAPIUrls;
        cmbRootCertificateProvider.ItemsSource = Global.RootCertProviders;

        cmbMainGirdOrientation.ItemsSource = Utils.GetEnumNames<EGirdOrientation>();

        _ = InitSettingFont();

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.LocalPort, v => v.txtlocalPort.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SecondLocalPortEnabled, v => v.togSecondLocalPortEnabled.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.UdpEnabled, v => v.togudpEnabled.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SniffingEnabled, v => v.togsniffingEnabled.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RouteOnly, v => v.togrouteOnly.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AllowLANConn, v => v.togAllowLANConn.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NewPort4LAN, v => v.togNewPort4LAN.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NewPort4LAN, v => v.txtuser.IsEnabled).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NewPort4LAN, v => v.txtpass.IsEnabled).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.User, v => v.txtuser.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Pass, v => v.txtpass.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.LogEnabled, v => v.toglogEnabled.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Loglevel, v => v.cmbloglevel.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DefFingerprint, v => v.cmbdefFingerprint.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DefUserAgent, v => v.cmbdefUserAgent.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.BindInterface, v => v.txtbindInterface.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Mux4RayConcurrency, v => v.txtmux4RayConcurrency.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Mux4RayXudpConcurrency, v => v.txtmux4RayXudpConcurrency.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Mux4RayXudpProxyUDP443, v => v.cmbmux4RayXudpProxyUDP443.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SendThrough, v => v.txtsendThrough.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Mux4SboxProtocol, v => v.cmbmux4SboxProtocol.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableCacheFile4Sbox, v => v.togenableCacheFile4Sbox.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.HyUpMbps, v => v.txtUpMbps.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.HyDownMbps, v => v.txtDownMbps.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableFragment, v => v.togenableFragment.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableFinalFragment, v => v.togenableFinalFragment.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FragmentPackets, v => v.cmbFragmentPackets.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FragmentLengths, v => v.txtFragmentLengths.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FragmentDelays, v => v.txtFragmentDelays.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FragmentMaxSplit, v => v.txtFragmentMaxSplit.Text).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.AutoRun, v => v.togAutoRun.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableStatistics, v => v.togEnableStatistics.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DisplayRealTimeSpeed, v => v.togDisplayRealTimeSpeed.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.KeepOlderDedupl, v => v.togKeepOlderDedupl.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DeduplicateAfterSubscriptionUpdate, v => v.chkDeduplicateAfterSubscriptionUpdate.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoHideStartup, v => v.togAutoHideStartup.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Hide2TrayWhenClose, v => v.togHide2TrayWhenClose.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.MacOSShowInDock, v => v.togMacOSShowInDock.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableDragDropSort, v => v.togEnableDragDropSort.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DoubleClick2Activate, v => v.togDoubleClick2Activate.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoUpdateInterval, v => v.txtautoUpdateInterval.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CurrentFontFamily, v => v.cmbcurrentFontFamily.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SpeedTestTimeout, v => v.cmbSpeedTestTimeout.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableProxyExitCleanup, v => v.chkEnableProxyExitCleanup.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ProxyExitAction, v => v.cmbProxyExitAction.SelectedIndex).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RecordNodeCheckHistory, v => v.chkRecordNodeCheckHistory.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RecoverProxyOnStartup, v => v.chkRecoverProxyOnStartup.IsChecked).DisposeWith(disposables);
            UpdateRussianRulesDate();
            AppEvents.RussianRulesCacheChanged.AsObservable().ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => UpdateRussianRulesDate()).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NodeCheckRecentCount, v => v.txtNodeCheckRecentCount.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NodeCheckRetentionDays, v => v.txtNodeCheckRetentionDays.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoSortAfterCheck, v => v.chkAutoSortAfterCheck.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SortChecksBySuccessRate, v => v.chkSortChecksBySuccessRate.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.HideFailedChecks, v => v.chkHideFailedChecks.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ShowSubscriptionColors, v => v.chkShowSubscriptionColors.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ShowSubscriptionColorInGroup, v => v.chkShowSubscriptionColorInGroup.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ShowSubscriptionColorInName, v => v.chkShowSubscriptionColorInName.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SpeedTestUrl, v => v.cmbSpeedTestUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SpeedPingTestUrl, v => v.cmbSpeedPingTestUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableFallbackPingUrls, v => v.chkEnableFallbackPingUrls.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.UseUpstreamRealPing, v => v.chkUseUpstreamRealPing.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FallbackPingUrls, v => v.txtFallbackPingUrls.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.UdpTestTarget, v => v.cmbUdpTestTarget.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.MixedConcurrencyCount, v => v.cmbMixedConcurrencyCount.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SubConvertUrl, v => v.cmbSubConvertUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.MainGirdOrientation, view => view.cmbMainGirdOrientation.SelectedIndex).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.GeoFileSourceUrl, v => v.cmbGetFilesSourceUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SrsFileSourceUrl, v => v.cmbSrsFilesSourceUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.EnableRussianRulesCache, v => v.chkEnableRussianRulesCache.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RussianRulesSource, v => v.txtRussianRulesSource.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RussianRulesMirrors, v => v.txtRussianRulesMirrors.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RoutingRulesSourceUrl, v => v.cmbRoutingRulesSourceUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IPAPIUrl, v => v.cmbIPAPIUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.RootCertProvider, v => v.cmbRootCertificateProvider.SelectedValue).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.NotProxyLocalAddress, v => v.tognotProxyLocalAddress.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SystemProxyAdvancedProtocol, v => v.cmbsystemProxyAdvancedProtocol.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SystemProxyExceptions, v => v.txtsystemProxyExceptions.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CustomSystemProxyPacPath, v => v.txtCustomSystemProxyPacPath.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CustomSystemProxyScriptPath, v => v.txtCustomSystemProxyScriptPath.Text).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.TunAutoRoute, v => v.togAutoRoute.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunStrictRoute, v => v.togStrictRoute.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunStack, v => v.cmbStack.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunMtu, v => v.cmbMtu.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunEnableIPv6Address, v => v.togEnableIPv6Address.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunIcmpRouting, v => v.cmbIcmpRoutingPolicy.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunEnableLegacyProtect, v => v.togEnableLegacyProtect.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunRouteExcludeAddress, v => v.txtRouteExcludeAddress.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunIPv4Address, v => v.cmbIpv4Address.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.TunIPv6Address, v => v.cmbIpv6Address.SelectedValue).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.CoreType1, v => v.cmbCoreType1.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType2, v => v.cmbCoreType2.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType3, v => v.cmbCoreType3.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType4, v => v.cmbCoreType4.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType5, v => v.cmbCoreType5.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType6, v => v.cmbCoreType6.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType7, v => v.cmbCoreType7.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType9, v => v.cmbCoreType9.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType14, v => v.cmbCoreType14.SelectedValue).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
        });
    }

    private void UpdateRussianRulesDate()
    {
        var date = RussianRulesCache.GetLastUpdate();
        txtRussianRulesUpdated.Text = date is { } updated
            ? $"Правила RUv1 обновлены: {updated:g}"
            : "Правила RUv1 обновлены: нет локальных файлов";
    }

    private void GeoSettingsLink_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            GoToGeoSettings();
            e.Handled = true;
        }
    }

    private void GeoSettingsLink_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            GoToGeoSettings();
            e.Handled = true;
        }
    }

    private void GoToGeoSettings()
    {
        settingsTabs.SelectedItem = tabV2rayNSettings;
        Dispatcher.UIThread.Post(() =>
        {
            txtautoUpdateInterval.BringIntoView();
            txtautoUpdateInterval.Focus();
        });
    }

    private async void SettingsTabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || e.Source != settingsTabs || settingsTabs.SelectedItem != tabQol || _loadingZapretAdapters)
        {
            return;
        }

        _loadingZapretAdapters = true;
        try
        {
            var selected = cmbZapretInterface.SelectedItem as ZapretTunCompatibility.Adapter;
            var adapters = await ZapretTunCompatibility.GetPhysicalAdaptersAsync();
            cmbZapretInterface.ItemsSource = adapters;
            cmbZapretInterface.SelectedItem = adapters.FirstOrDefault(adapter => adapter.Id == selected?.Id);
            if (adapters.Length == 1)
            {
                cmbZapretInterface.SelectedIndex = 0;
            }
            txtZapretStrategyStatus.Text = adapters.Length == 0 ? "Нет подключённых физических адаптеров." : "";
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ZapretTunCompatibility), ex);
            cmbZapretInterface.ItemsSource = null;
            txtZapretStrategyStatus.Text = "Не удалось получить список адаптеров Windows.";
        }
        finally
        {
            _loadingZapretAdapters = false;
        }
    }

    private async void ConfigureZapretServiceBinding_Click(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || _changingZapretServiceBinding)
        {
            return;
        }

        var remove = sender == btnRemoveZapretServiceBinding;
        var adapter = cmbZapretInterface.SelectedItem as ZapretTunCompatibility.Adapter;
        if (!remove && adapter == null)
        {
            return;
        }

        _changingZapretServiceBinding = true;
        UpdateZapretServiceButtons();
        try
        {
            var result = await ZapretTunCompatibility.ConfigureServiceBindingAsync(remove ? null : adapter!.Id);
            txtZapretStrategyStatus.Text = result switch
            {
                ZapretTunCompatibility.ServiceBindingResult.Success when remove => "Автопривязка отключена. Настройки службы сохранены.",
                ZapretTunCompatibility.ServiceBindingResult.Success => $"Автопривязка к «{adapter!.Name}» включена.",
                ZapretTunCompatibility.ServiceBindingResult.NotTunStrategy => "Служба zapret не установлена с копией (TUN N). Выберите такую копию в service.bat.",
                ZapretTunCompatibility.ServiceBindingResult.Cancelled => "Запрос прав администратора отменён.",
                _ => "Не удалось изменить задачу автопривязки в планировщике Windows.",
            };
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ZapretTunCompatibility), ex);
            txtZapretStrategyStatus.Text = "Не удалось открыть настройку автопривязки службы zapret.";
        }
        finally
        {
            _changingZapretServiceBinding = false;
            UpdateZapretServiceButtons();
        }
    }

    private void UpdateZapretServiceButtons()
    {
        btnBindZapretService.IsEnabled = !_changingZapretServiceBinding && cmbZapretInterface.SelectedItem != null;
        btnRemoveZapretServiceBinding.IsEnabled = !_changingZapretServiceBinding;
    }

    private async void CreateZapretStrategy_Click(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || cmbZapretInterface.SelectedItem is not ZapretTunCompatibility.Adapter adapter)
        {
            return;
        }

        btnZapretStrategy.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите стратегию Flowseal",
                FileTypeFilter = [new FilePickerFileType("Стратегия Flowseal (*.bat)") { Patterns = ["*.bat"] }],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } source)
            {
                var copy = await ZapretTunCompatibility.CreateStrategyCopyAsync(source, adapter.Index);
                txtZapretStrategyStatus.Text = $"Копия готова: «{Path.GetFileName(copy)}». Остановите старую стратегию и запустите копию. Если zapret работает как служба, выберите копию при переустановке через service.bat.";
            }
        }
        catch (InvalidDataException ex)
        {
            txtZapretStrategyStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ZapretTunCompatibility), ex);
            txtZapretStrategyStatus.Text = "Не удалось сохранить копию. Проверьте права на запись и имя файла.";
        }
        finally
        {
            btnZapretStrategy.IsEnabled = cmbZapretInterface.SelectedItem != null;
        }
    }

    private async Task InitSettingFont()
    {
        var lstFonts = await GetFonts();

        lstFonts.Add(string.Empty);
        cmbcurrentFontFamily.ItemsSource = lstFonts;
    }

    private async Task<List<string>> GetFonts()
    {
        await Task.CompletedTask;

        var lstFonts = new List<string>();
        try
        {
            var lst = FontManager.Current.SystemFonts
                .Select(t => t.Name)
                .Append(GetDefaultFontFamilyName())
                .Where(IsInstalledFontFamilyName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t)
                .ToList();
            return lst;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("GetFonts", ex);
        }
        return lstFonts;
    }

    private static string GetDefaultFontFamilyName() => "Noto Sans SC";

    private static bool IsInstalledFontFamilyName(string fontFamilyName)
    {
        return fontFamilyName.IsNotEmpty()
               && !IsCssFontFamilyAlias(fontFamilyName);
    }

    private static bool IsCssFontFamilyAlias(string fontFamilyName)
    {
        return fontFamilyName.StartsWith("-", StringComparison.Ordinal)
               || fontFamilyName.Equals("BlinkMacSystemFont", StringComparison.OrdinalIgnoreCase);
    }

    private void ClbdestOverride_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel != null)
        {
            ViewModel.DestOverride = clbdestOverride.SelectedItems.Cast<string>().ToList();
        }
    }

    private async void BtnBrowseCustomSystemProxyPacPath_Click(object? sender, RoutedEventArgs e)
    {
        var fileName = await UI.OpenFileDialog(null);
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        txtCustomSystemProxyPacPath.Text = fileName;
    }

    private async void BtnBrowseCustomSystemProxyScriptPath_Click(object? sender, RoutedEventArgs e)
    {
        var fileName = await UI.OpenFileDialog(null);
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        txtCustomSystemProxyScriptPath.Text = fileName;
    }

    private void Window_Loaded(object? sender, RoutedEventArgs e)
    {
        if (OperatingSystem.IsWindows() && ViewModel?.OpenZapretSettings == true)
        {
            settingsTabs.SelectedItem = tabQol;
            Dispatcher.UIThread.Post(() =>
            {
                cmbZapretInterface.Focus();
                zapretSettings.BringIntoView();
                btnBindZapretService.BringIntoView();
            }, DispatcherPriority.Loaded);
            return;
        }

        btnCancel.Focus();
    }
}
