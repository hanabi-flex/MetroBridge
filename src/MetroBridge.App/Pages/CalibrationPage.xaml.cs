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
        bridge.StatusUpdated += ShowStatus;
        Loaded += (sender, e) => { Show(); ShowStatus(); };
    }

    private void Show()
    {
        var selected = bridge.Host.Selected;
        // A draft belongs to the controller it was started with.
        if (draft != null && selected != null && draft.Device != selected.Identity) draft = null;
        var used = bridge.Settings.Calibration;
        CurrentCard.Description = selected == null ? "컨트롤러를 연결하면 실측 패턴이 적용됩니다."
            : used.Device != selected.Identity ? "다른 USB 포트에서 등록한 패턴입니다. Hmmsim Metro를 고르면 실측 패턴으로 바뀝니다."
            : Problem(used) ?? (Same(used, Calibration.MeasuredHid(used.Device)) ? "실측 패턴" : "직접 등록한 패턴");
        MeasuredButton.IsEnabled = selected != null;

        var registered = draft?.Samples.Keys.ToArray() ?? [];
        PowerStrip.ShowActive(registered);
        BrakeStrip.ShowActive(registered);
        ButtonStrip.ShowActive(registered);
        string problem = draft == null ? null : Problem(draft);
        DraftText.Text = draft == null ? "기준점을 등록하면 시작합니다." : registered.Length + "/" + Calibration.Labels.Length + " 등록" + (problem == null ? " · 저장할 수 있습니다." : registered.Length == Calibration.Labels.Length ? " · " + problem : "");
        StepBox.IsEnabled = CaptureButton.IsEnabled = DiscardButton.IsEnabled = draft != null;
        ApplyButton.IsEnabled = draft != null && problem == null;
    }

    private void ShowStatus()
    {
        Editor.IsEnabled = !bridge.Status.Busy;
        NeutralButton.IsEnabled = bridge.Status.InputPresent;
        BusyInfo.IsOpen = bridge.Status.Busy;
        RawText.Text = bridge.Status.InputPresent ? bridge.Status.Raw : "컨트롤러 입력 없음";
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
            App.Window.Notify("실측 패턴을 적용했습니다.");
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
        if (draft == null || draft.Device != device) throw new InvalidOperationException("먼저 이 장치의 기준점을 등록하세요.");
        string label = (string)StepBox.SelectedItem;
        draft.Samples[label] = pattern;
        string[] group = new[] { Calibration.Power, Calibration.Brake, Calibration.Buttons }.First(x => x.Contains(label));
        // P0 and P4 are expected to share one report.
        string duplicate = group.FirstOrDefault(x => x != label && draft.Samples.TryGetValue(x, out ulong other) && other == pattern
            && !(label is "P0" or "P4" && x is "P0" or "P4"));
        if (duplicate != null) App.Window.Notify(label + "의 신호가 " + duplicate + "와 같습니다. 위치를 확인하세요.", GrowlCardSeverity.Warning);
        if (StepBox.SelectedIndex < Calibration.Labels.Length - 1) StepBox.SelectedIndex++;
        Show();
    });

    private void OnDiscard(object sender, RoutedEventArgs e) { draft = null; Show(); }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var complete = draft;
        draft = null;
        if (bridge.Change(x => x.Calibration = complete)) App.Window.Notify("컨트롤러 등록을 저장했습니다.");
        else { draft = complete; Show(); }
    }
}
