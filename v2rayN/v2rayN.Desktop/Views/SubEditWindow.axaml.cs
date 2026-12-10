using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public partial class SubEditWindow : WindowBase<SubEditViewModel>
{
    private bool _initializingSubscriptionColor = true;

    public SubEditWindow()
    {
        InitializeComponent();
        hwidOptions.IsVisible = OperatingSystem.IsWindows();

        Loaded += Window_Loaded;
        btnCancel.Click += (s, e) => Close();

        cmbConvertTarget.ItemsSource = Global.SubConvertTargets;
        cmbCustomCoreType.ItemsSource = Utils.GetEnumNames<ECoreType>().Where(t => t != nameof(ECoreType.v2rayN)).ToList().AppendEmpty();

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.SelectedSource.Remarks, v => v.txtRemarks.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Url, v => v.txtUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.UseDeviceHwid, v => v.chkUseDeviceHwid.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.ProviderScopedHwid, v => v.chkProviderScopedHwid.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.MoreUrl, v => v.txtMoreUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Enabled, v => v.togEnable.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.AutoUpdateInterval, v => v.txtAutoUpdateInterval.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.UserAgent, v => v.txtUserAgent.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.RequestHeaders, v => v.txtRequestHeaders.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Sort, v => v.txtSort.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Filter, v => v.txtFilter.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.ConvertTarget, v => v.cmbConvertTarget.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.PrevProfile, v => v.txtPrevProfile.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NextProfile, v => v.txtNextProfile.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.PreSocksPort, v => v.txtPreSocksPort.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Memo, v => v.txtMemo.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CustomCoreType, v => v.cmbCustomCoreType.SelectedValue).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.SelectPrevProfileCmd, v => v.btnSelectPrevProfile).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SelectNextProfileCmd, v => v.btnSelectNextProfile).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
        });
    }

    private void Window_Loaded(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedSource.DisplayColor is { Length: 7 } value && value[0] == '#'
            && Color.TryParse(value, out var color))
        {
            subscriptionColorPicker.Color = color;
        }
        else
        {
            ClearSubscriptionColor(null, e);
        }
        _initializingSubscriptionColor = false;
        txtRemarks.Focus();
    }

    private void SubscriptionColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_initializingSubscriptionColor || ViewModel is not { } viewModel)
        {
            return;
        }

        var color = e.NewColor;
        viewModel.SelectedSource.DisplayColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        subscriptionColorPicker.ClearValue(ColorPicker.ContentProperty);
    }

    private void ClearSubscriptionColor(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            viewModel.SelectedSource.DisplayColor = null;
        }

        _initializingSubscriptionColor = true;
        subscriptionColorPicker.Color = Color.FromRgb(127, 127, 127);
        subscriptionColorPicker.Content = Resources["EmptySubscriptionColorPreview"];
        _initializingSubscriptionColor = false;
    }
}
