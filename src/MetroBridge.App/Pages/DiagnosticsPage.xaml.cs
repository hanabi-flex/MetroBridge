using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Pages;

public sealed partial class DiagnosticsPage : Page
{
    private const int VisibleLines = 300;
    private readonly BridgeService bridge = App.Bridge;
    private bool logChanged = true;

    public DiagnosticsPage()
    {
        InitializeComponent();
        PowerBox.ItemsSource = Calibration.Power;
        BrakeBox.ItemsSource = Calibration.Brake;
        PowerBox.SelectedIndex = BrakeBox.SelectedIndex = 0;
        bridge.LineAdded += line => logChanged = true;
        bridge.StatusUpdated += ShowStatus;
        Loaded += (sender, e) => { logChanged = true; LogBox.Select(0, 0); ShowStatus(); };
    }

    public Strings Strings => App.Strings;

    private void ShowStatus()
    {
        if (!IsLoaded) return;
        var status = bridge.Status;
        RawText.Text = status.Raw.Length > 0 ? status.Raw : string.IsNullOrEmpty(status.InputError) ? Strings.Get("diagnostics.noinput") : status.InputError;
        SendButton.IsEnabled = status.Connected && status.Target == GameTarget.Hmmsim;
        // Leave the text alone while the user is selecting from it.
        if (!logChanged || LogBox.SelectionLength > 0) return;
        logChanged = false;
        LogBox.Text = string.Join("\r", bridge.Lines.TakeLast(VisibleLines).Reverse());
    }

    private void OnCompose(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        var profile = bridge.Settings.Profiles.First(x => x.Name == bridge.Settings.ProfileName);
        var value = profile.Convert((string)PowerBox.SelectedItem, (string)BrakeBox.SelectedItem);
        ManualBox.Text = Protocol.Frame(value.Item1, value.Item2, new Dictionary<string, string>());
    });

    private void OnSend(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        bridge.Host.SendManual(ManualBox.Text);
        App.Window.Notify(Strings.Get("diagnostics.manual.sent"));
    });

    private void OnOpenFolder(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        System.IO.Directory.CreateDirectory(bridge.Directory);
        using var process = Process.Start(new ProcessStartInfo(bridge.Directory) { UseShellExecute = true });
    });
}
