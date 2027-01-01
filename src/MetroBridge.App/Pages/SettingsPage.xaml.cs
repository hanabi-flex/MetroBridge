using System;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace MetroBridge.App.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly BridgeService bridge = App.Bridge;
    private bool loading;

    public SettingsPage()
    {
        loading = true;
        InitializeComponent();
        loading = false;
        AboutCard.Header = "MetroBridge " + typeof(App).Assembly.GetName().Version.ToString(3);
        bridge.SettingsChanged += Show;
        bridge.StatusUpdated += ShowBusy;
        Loaded += (sender, e) => { Show(); ShowBusy(); };
    }

    private void Show()
    {
        loading = true;
        var settings = bridge.Settings;
        AutoSwitch.IsOn = settings.AutoConnect;
        ReconnectSwitch.IsOn = settings.Reconnect;
        IntervalBox.Value = settings.Interval;
        FilterBox.Value = settings.Filter;
        LossSwitch.IsOn = settings.SendOnDisconnect;
        LossPowerBox.Value = (double)settings.DisconnectPower;
        LossBrakeBox.Value = settings.DisconnectBrake;
        loading = false;
    }

    private void ShowBusy()
    {
        ConnectionGroup.IsEnabled = ImportButton.IsEnabled = !bridge.Status.Busy;
        BusyInfo.IsOpen = bridge.Status.Busy;
    }

    private void OnChanged(object sender, RoutedEventArgs e) => Save();

    private void OnNumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (loading) return;
        // An emptied box returns to the saved value.
        if (double.IsNaN(args.NewValue)) Show();
        else Save();
    }

    private void Save()
    {
        if (loading) return;
        bool saved = bridge.Change(x =>
        {
            x.AutoConnect = AutoSwitch.IsOn;
            x.Reconnect = ReconnectSwitch.IsOn;
            x.Interval = (int)Math.Round(IntervalBox.Value);
            x.Filter = (int)Math.Round(FilterBox.Value);
            x.SendOnDisconnect = LossSwitch.IsOn;
            x.DisconnectPower = (decimal)Math.Round(LossPowerBox.Value, 1);
            x.DisconnectBrake = (int)Math.Round(LossBrakeBox.Value);
        }, false);
        if (!saved) Show();
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker(App.Window.AppWindow.Id) { SuggestedFileName = "metro-settings", DefaultFileExtension = ".json" };
        picker.FileTypeChoices.Add("JSON", [".json"]);
        var file = await picker.PickSaveFileAsync();
        if (file != null && bridge.Export(file.Path)) App.Window.Notify("설정을 내보냈습니다.");
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        var file = await picker.PickSingleFileAsync();
        if (file != null && bridge.Import(file.Path)) App.Window.Notify("설정을 가져왔습니다.");
    }
}
