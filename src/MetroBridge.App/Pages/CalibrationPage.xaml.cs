using System;
using System.Linq;
using DevWinUI;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Pages;

/// <summary>Registers positions into a draft so that the calibration in use stays valid until the draft is complete.</summary>
public sealed partial class CalibrationPage : Page
{
    private readonly BridgeService bridge = App.Bridge;
    private Calibration draft;

    public CalibrationPage()
    {
        InitializeComponent();
        PowerStrip.SetLabels(Calibration.Power);
        BrakeStrip.SetLabels(Calibration.Brake);
        ButtonStrip.SetLabels(Calibration.Buttons);
        StepBox.ItemsSource = Calibration.Labels;
        StepBox.SelectedIndex = 0;
        bridge.SettingsChanged += Show;
        Strings.PropertyChanged += (sender, e) => Show();
        bridge.StatusUpdated += ShowStatus;
        Loaded += (sender, e) => { Show(); ShowStatus(); };
    }

    public Strings Strings => App.Strings;

    private void Show()
    {
        var selected = bridge.Host.Selected;
        // A draft belongs to the controller it was started with.
        if (draft != null && selected != null && draft.Device != selected.Identity) draft = null;
        var used = bridge.Settings.Calibration;
        CurrentCard.Description = selected == null ? Strings.Get("calibration.state.nodevice")
            : used.Device != selected.Identity ? Strings.Get("calibration.state.otherport")
            : Problem(used) ?? (Same(used, Calibration.MeasuredHid(used.Device)) ? Strings.Get("calibration.state.measured") : Strings.Get("calibration.state.manual"));
        MeasuredButton.IsEnabled = selected != null;

        var registered = draft?.Samples.Keys.ToArray() ?? [];
        PowerStrip.ShowActive(registered);
        BrakeStrip.ShowActive(registered);
        ButtonStrip.ShowActive(registered);
        string problem = draft == null ? null : Problem(draft);
        string state = draft == null ? "empty" : problem == null ? "ready" : registered.Length == Calibration.Labels.Length ? "problem" : "progress";
        DraftText.Text = Strings.Format("calibration.draft." + state, ("count", registered.Length), ("total", Calibration.Labels.Length), ("problem", problem));
        StepBox.IsEnabled = CaptureButton.IsEnabled = DiscardButton.IsEnabled = draft != null;
        ApplyButton.IsEnabled = draft != null && problem == null;
    }

    private void ShowStatus()
    {
        Editor.IsEnabled = !bridge.Status.Busy;
        NeutralButton.IsEnabled = bridge.Status.InputPresent;
        BusyInfo.IsOpen = bridge.Status.Busy;
        RawText.Text = bridge.Status.InputPresent ? bridge.Status.Raw : Strings.Get("calibration.noinput");
    }

    private static string Problem(Calibration calibration)
    {
        try { calibration.Validate(); return null; }
        catch (InvalidOperationException e) { return e.Message; }
    }

    private static bool Same(Calibration a, Calibration b) =>
        a.Samples.Count == b.Samples.Count && a.Samples.All(x => b.Samples.TryGetValue(x.Key, out ulong value) && value == x.Value);

    private void OnMeasured(object sender, RoutedEventArgs e)
    {
        if (bridge.Host.Selected is { } device && bridge.Change(x => x.Calibration = Calibration.MeasuredHid(device.Identity)))
            App.Window.Notify(Strings.Get("calibration.restored"));
    }

    private void OnNeutral(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        ulong pattern = bridge.Host.CapturePattern(out string device);
        draft = new Calibration { Neutral = pattern, Device = device, HidLeftPriority = true };
        StepBox.SelectedIndex = 0;
        Show();
    });

    private void OnCapture(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        ulong pattern = bridge.Host.CapturePattern(out string device);
        if (draft == null || draft.Device != device) throw new InvalidOperationException(Strings.Get("calibration.error.reference"));
        string label = (string)StepBox.SelectedItem;
        draft.Samples[label] = pattern;
        string[] group = new[] { Calibration.Power, Calibration.Brake, Calibration.Buttons }.First(x => x.Contains(label));
        // P0 and P4 are expected to share one report.
        string duplicate = group.FirstOrDefault(x => x != label && draft.Samples.TryGetValue(x, out ulong other) && other == pattern
            && !(label is "P0" or "P4" && x is "P0" or "P4"));
        if (duplicate != null) App.Window.Notify(Strings.Format("calibration.duplicate", ("name", label), ("other", duplicate)), GrowlCardSeverity.Warning);
        if (StepBox.SelectedIndex < Calibration.Labels.Length - 1) StepBox.SelectedIndex++;
        Show();
    });

    private void OnDiscard(object sender, RoutedEventArgs e) { draft = null; Show(); }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var complete = draft;
        draft = null;
        if (bridge.Change(x => x.Calibration = complete)) App.Window.Notify(Strings.Get("calibration.saved"));
        else { draft = complete; Show(); }
    }
}
