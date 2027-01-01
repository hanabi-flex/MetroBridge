using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Pages;

public sealed partial class DrivePage : Page
{
    private readonly BridgeService bridge = App.Bridge;
    private bool loading;

    public DrivePage()
    {
        loading = true;
        InitializeComponent();
        PowerStrip.SetLabels(Calibration.Power);
        BrakeStrip.SetLabels(Calibration.Brake);
        ButtonStrip.SetLabels(Calibration.Buttons);
        loading = false;
        // The closed boxes keep the text their selection was made with. The items themselves change after this event.
        Strings.PropertyChanged += (sender, e) => DispatcherQueue.TryEnqueue(() =>
        {
            loading = true;
            foreach (var box in new[] { DsdBox, ReverserBox }) Reselect(box);
            loading = false;
        });
        bridge.SettingsChanged += ShowSettings;
        bridge.StatusUpdated += ShowStatus;
        Loaded += (sender, e) => { ShowSettings(); ShowStatus(); };
    }

    public Strings Strings => App.Strings;
    private bool IsJrets => bridge.Settings.Target == GameTarget.Jrets;

    internal static void Reselect(ComboBox box)
    {
        int index = box.SelectedIndex;
        box.SelectedIndex = -1;
        box.SelectedIndex = index;
    }

    private void ShowSettings()
    {
        loading = true;
        try
        {
            var settings = bridge.Settings;
            TargetToggle.SelectedIndex = (int)settings.Target;
            var hmmsim = IsJrets ? Visibility.Collapsed : Visibility.Visible;
            PortCard.Visibility = ProfileCard.Visibility = SwitchGroup.Visibility = SyncButton.Visibility = hmmsim;
            JretsGroup.Visibility = IsJrets ? Visibility.Visible : Visibility.Collapsed;

            var devices = bridge.Host.Devices;
            DeviceBox.ItemsSource = devices;
            DeviceBox.SelectedItem = devices.FirstOrDefault(x => x.Identity == bridge.Host.Selected?.Identity);

            var ports = SerialPort.GetPortNames().Distinct().OrderBy(x => x.Length).ThenBy(x => x).ToList();
            // Keep showing the saved port while its virtual pair is not running.
            if (!string.IsNullOrEmpty(settings.Port) && !ports.Contains(settings.Port)) ports.Insert(0, settings.Port);
            if (string.IsNullOrEmpty(settings.Port) && ports.Count > 0 && !bridge.Status.Busy) bridge.Try(() => bridge.Host.Change(x => x.Port = ports[0]));
            PortBox.ItemsSource = ports;
            PortBox.SelectedItem = settings.Port;

            ProfileBox.ItemsSource = settings.Profiles.Select(x => x.Name).ToList();
            ProfileBox.SelectedItem = settings.ProfileName;
        }
        finally { loading = false; }
    }

    private void ShowStatus()
    {
        var status = bridge.Status;
        var view = status.View;
        bool jrets = status.Target == GameTarget.Jrets;
        PowerStrip.ShowPosition(view.PowerIndex);
        BrakeStrip.ShowPosition(view.BrakeIndex, Calibration.Brake.Length - 1);
        ButtonStrip.ShowActive(view.Pressed);
        OutputPower.Text = view.OutputPower ?? "—";
        OutputBrake.Text = view.OutputBrake ?? "—";

        // Another connection must not start while an elevated copy is about to replace this one.
        TargetToggle.IsEnabled = ConnectionGroup.IsEnabled = !status.Busy && !restarting;
        ConnectButton.IsEnabled = !restarting;
        ConnectButton.Visibility = status.Busy ? Visibility.Collapsed : Visibility.Visible;
        DisconnectButton.Visibility = status.Busy ? Visibility.Visible : Visibility.Collapsed;
        DisconnectButton.IsEnabled = status.Requested;
        ConnectButton.Content = bridge.NeedsElevation ? Strings.Get("drive.button.connect.admin") : Strings.Get("drive.button.connect");
        SyncButton.IsEnabled = status.InputPresent;

        bool sending = jrets ? view.Synchronized : status.Connected && view.OutputPower != null;
        ActiveDot.Visibility = sending ? Visibility.Visible : Visibility.Collapsed;
        WaitingDot.Visibility = status.Busy && !sending ? Visibility.Visible : Visibility.Collapsed;
        IdleDot.Visibility = status.Busy ? Visibility.Collapsed : Visibility.Visible;
        (StatusTitle.Text, StatusDetail.Text) = jrets ? DescribeJrets(status) : DescribeHmmsim(status);
        InputHint.Text = DescribeInput(status);
    }

    private (string, string) DescribeHmmsim(BridgeStatus status)
    {
        if (!status.Busy) return (Strings.Get("drive.status.idle.title"), Strings.Get("drive.status.idle.hmmsim"));
        if (!status.Requested) return (Strings.Get("drive.status.closing.title"), bridge.Settings.Port);
        if (!status.Connected) return (Strings.Get("drive.status.opening.title"), Strings.Format("drive.status.opening.hmmsim", ("port", bridge.Settings.Port)));
        if (!status.InputPresent) return (Strings.Get("drive.status.waiting.title"), status.View.OutputBrake != null
            ? Strings.Get("drive.status.waiting.emergency")
            : Strings.Get("drive.status.waiting.settle"));
        if (status.View.OutputPower == null) return (Strings.Get("drive.status.standby.title"), status.View.NeedsPowerSync ? Strings.Get("drive.status.standby.sync") : Strings.Get("input.settling"));
        return (Strings.Get("drive.status.sending.hmmsim"), bridge.Settings.Port + " · " + bridge.Settings.ProfileName);
    }

    private (string, string) DescribeJrets(BridgeStatus status)
    {
        if (!status.Busy)
        {
            if (bridge.NeedsElevation) return (Strings.Get("drive.status.idle.title"), Strings.Get("drive.status.idle.elevate"));
            return (Strings.Get("drive.status.idle.title"), bridge.Buttons.IsEmpty ? Strings.Get("drive.status.idle.nobuttons") : Strings.Get("drive.status.idle.jrets"));
        }
        if (!status.Requested) return (Strings.Get("drive.status.closing.title"), Strings.Get("drive.status.closing.jrets"));
        if (!status.Connected) return (Strings.Get("drive.status.creating.title"), Strings.Get("drive.status.creating.desc"));
        if (!status.InputPresent) return (Strings.Get("drive.status.waiting.title"), Strings.Get("drive.status.waiting.jrets"));
        if (status.View.Synchronized) return (Strings.Get("drive.status.sending.jrets"), Strings.Get("drive.status.sending.jrets.desc"));
        return (Strings.Get("drive.status.unsynced.title"), status.View.GameForeground ? Strings.Get("drive.status.unsynced.ready") : Strings.Get("drive.status.unsynced.switch"));
    }

    private string DescribeInput(BridgeStatus status)
    {
        if (!status.InputPresent) return string.IsNullOrEmpty(status.InputError) ? Strings.Get("drive.hint.nocontroller") : status.InputError;
        var view = status.View;
        if (view.NeedsPowerSync) return status.Target == GameTarget.Jrets
            ? Strings.Get("drive.hint.sync.jrets")
            : Strings.Get("drive.hint.sync.hmmsim");
        if (view.Brake != null && Array.IndexOf(Calibration.Brake, view.Brake) < 0) return Strings.Format("drive.hint.between", ("position", view.Brake));
        return view.Power == null || view.Brake == null ? Strings.Get("drive.hint.checking") : "";
    }

    private void OnTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || TargetToggle.SelectedIndex < 0) return;
        bridge.Change(x => x.Target = (GameTarget)TargetToggle.SelectedIndex);
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || DeviceBox.SelectedItem is not IController device) return;
        if (bridge.Try(() => bridge.Host.Select(device))) bridge.Change(x => x.Device = device.Identity, false);
    }

    private void OnPortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && PortBox.SelectedItem is string port) bridge.Change(x => x.Port = port, false);
    }

    private void OnProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && ProfileBox.SelectedItem is string name) bridge.Change(x => x.ProfileName = name, false);
    }

    private void OnSwitchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        var switches = new Dictionary<string, string>();
        if ((DsdBox.SelectedItem as ComboBoxItem)?.Tag is string dsd && dsd != "") switches["DSD"] = dsd;
        if ((ReverserBox.SelectedItem as ComboBoxItem)?.Tag is string reverser && reverser != "") switches["Reverser"] = reverser;
        bridge.Host.SetSwitches(switches);
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        bridge.Try(bridge.Host.RefreshDevices);
        ShowSettings();
    }

    private void OnSynchronize(object sender, RoutedEventArgs e) => bridge.Try(bridge.Host.SynchronizeP0);

    private bool restarting;

    private async void OnConnect(object sender, RoutedEventArgs e)
    {
        if (!bridge.NeedsElevation) { bridge.Connect(); return; }
        if (restarting) return;
        restarting = true;
        try
        {
            if (await App.Window.ConfirmAsync(Strings.Get("drive.elevate.title"), Strings.Get("drive.elevate.body"), Strings.Get("drive.elevate.accept"))
                && (App.Window.MayClose == null || await App.Window.MayClose())
                && await bridge.RestartElevatedAsync()) App.Window.Close(true);
        }
        finally { restarting = false; }
    }

    private void OnDisconnect(object sender, RoutedEventArgs e) => bridge.Disconnect();
}
