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
        bridge.SettingsChanged += ShowSettings;
        bridge.StatusUpdated += ShowStatus;
        Loaded += (sender, e) => { ShowSettings(); ShowStatus(); };
    }

    private bool IsJrets => bridge.Settings.Target == GameTarget.Jrets;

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

        TargetToggle.IsEnabled = ConnectionGroup.IsEnabled = !status.Busy;
        ConnectButton.Visibility = status.Busy ? Visibility.Collapsed : Visibility.Visible;
        DisconnectButton.Visibility = status.Busy ? Visibility.Visible : Visibility.Collapsed;
        DisconnectButton.IsEnabled = status.Requested;
        ConnectButton.Content = bridge.NeedsElevation ? "관리자로 연결" : "연결";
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
        if (!status.Busy) return ("연결 안 됨", "컨트롤러 입력은 연결하지 않아도 확인할 수 있습니다.");
        if (!status.Requested) return ("연결 해제 중", bridge.Settings.Port);
        if (!status.Connected) return ("연결 시도 중", bridge.Settings.Port + " 포트를 여는 중입니다.");
        if (!status.InputPresent) return ("컨트롤러 대기", status.View.OutputBrake != null
            ? "컨트롤러가 분리되어 비상제동을 송신합니다. 다시 연결한 뒤 실제 P0에서 동기화하세요."
            : "컨트롤러를 연결하고 입력이 안정되기를 기다리세요.");
        if (status.View.OutputPower == null) return ("송신 대기", status.View.NeedsPowerSync ? "역행 핸들을 실제 P0에 놓고 P0 동기화를 누르세요." : "컨트롤러 입력이 안정되기를 기다립니다.");
        return ("Hmmsim Metro로 송신 중", bridge.Settings.Port + " · " + bridge.Settings.ProfileName);
    }

    private (string, string) DescribeJrets(BridgeStatus status)
    {
        if (!status.Busy)
        {
            if (bridge.NeedsElevation) return ("연결 안 됨", "가상 컨트롤러를 만들려면 관리자 권한으로 다시 시작해야 합니다.");
            return ("연결 안 됨", bridge.Buttons.IsEmpty ? "지정된 버튼 기능이 없습니다. JRETS 버튼에서 먼저 지정할 수 있습니다." : "연결하면 가상 Xbox 360 컨트롤러를 만듭니다.");
        }
        if (!status.Requested) return ("연결 해제 중", "가상 컨트롤러를 제거하고 있습니다.");
        if (!status.Connected) return ("가상 컨트롤러 생성 중", "잠시 기다려 주세요.");
        if (!status.InputPresent) return ("컨트롤러 대기", "SLPH-00051을 연결하세요. 가상 컨트롤러는 유지됩니다.");
        if (status.View.Synchronized) return ("JRETS로 송신 중", "게임 HUD의 노치와 게임 출력이 다르면 다시 동기화하세요.");
        return ("동기화 대기", status.View.GameForeground ? "노치를 맞추고 SELECT+START를 1초 누르세요." : "게임 창으로 전환한 뒤 SELECT+START를 1초 누르세요.");
    }

    private static string DescribeInput(BridgeStatus status)
    {
        if (!status.InputPresent) return string.IsNullOrEmpty(status.InputError) ? "컨트롤러가 연결되지 않았습니다." : status.InputError;
        var view = status.View;
        if (view.NeedsPowerSync) return status.Target == GameTarget.Jrets
            ? "P0과 P4의 신호가 같아 동기화 전에는 역행 위치를 표시하지 않습니다."
            : "P0과 P4의 신호가 같습니다. 역행 핸들을 실제 P0에 놓고 동기화하세요.";
        if (view.Brake != null && Array.IndexOf(Calibration.Brake, view.Brake) < 0) return "제동 핸들이 노치 사이에 있어 직전 위치를 유지합니다. " + view.Brake;
        return view.Power == null || view.Brake == null ? "핸들 위치를 확인하는 중입니다." : "";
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

    private async void OnConnect(object sender, RoutedEventArgs e)
    {
        if (!bridge.NeedsElevation) { bridge.Connect(); return; }
        if (await App.Window.ConfirmAsync("관리자 권한 필요", "JRETS용 가상 컨트롤러를 만들려면 관리자 권한이 필요합니다. MetroBridge를 다시 시작하고 바로 연결할까요?", "다시 시작")
            && (App.Window.MayClose == null || await App.Window.MayClose())
            && bridge.RestartElevated()) App.Window.Close(true);
    }

    private void OnDisconnect(object sender, RoutedEventArgs e) => bridge.Disconnect();
}
