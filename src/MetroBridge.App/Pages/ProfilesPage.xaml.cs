using System;
using System.Collections.Generic;
using System.Linq;
using MetroBridge.App.Controls;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace MetroBridge.App.Pages;

public sealed partial class ProfilesPage : Page
{
    private readonly BridgeService bridge = App.Bridge;
    private readonly NumberBox[] power, brake;
    private readonly Dictionary<string, MappingRow> rows = new();
    private readonly Dictionary<NumberBox, TextBox> inputs = new();
    private bool loading, dirty;
    private string current;

    public ProfilesPage()
    {
        loading = true;
        InitializeComponent();
        power = Calibration.Power.Select(name => AddNotch(PowerGrid, name, 4)).ToArray();
        brake = Calibration.Brake.Select(name => AddNotch(BrakeGrid, name, 9)).ToArray();
        foreach (string button in Calibration.Buttons)
        {
            var row = new MappingRow(button);
            row.Edited += MarkDirty;
            rows[button] = row;
            MappingRows.Children.Add(row);
        }
        loading = false;
        bridge.SettingsChanged += Refresh;
        bridge.StatusUpdated += ShowBusy;
        Loaded += (sender, e) => { Refresh(); ShowBusy(); };
        App.Window.MayClose = MayDiscardAsync;
    }

    private Profile Find(string name) => bridge.Settings.Profiles.FirstOrDefault(x => x.Name == name);

    private NumberBox AddNotch(Panel panel, string name, double maximum)
    {
        var box = new NumberBox { Header = name, Minimum = 0, Maximum = maximum, Width = 74, MinWidth = 0, SmallChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
        AutomationProperties.SetName(box, name + " 출력");
        box.ValueChanged += (sender, e) => MarkDirty();
        // ValueChanged waits until the focus leaves, which would keep the save button disabled while typing.
        box.Loaded += (sender, e) =>
        {
            if (inputs.ContainsKey(box) || FindInput(box) is not { } input) return;
            inputs[box] = input;
            input.TextChanged += (_, _) => { if (input.Text != box.Text) MarkDirty(); };
        };
        panel.Children.Add(box);
        return box;
    }

    private static TextBox FindInput(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as TextBox ?? FindInput(child)) is { } input) return input;
        }
        return null;
    }

    private double ReadNotch(NumberBox box)
    {
        if (!inputs.TryGetValue(box, out var input) || input.Text == box.Text) return box.Value;
        return double.TryParse(input.Text, out double typed) ? typed : double.NaN;
    }

    // Follows settings made elsewhere but never discards an unsaved edit.
    private void Refresh()
    {
        bool wasLoading = loading;
        loading = true;
        ProfileBox.ItemsSource = bridge.Settings.Profiles.Select(x => x.Name).ToList();
        if (Find(current) == null) { current = bridge.Settings.ProfileName; dirty = false; }
        ProfileBox.SelectedItem = current;
        loading = wasLoading;
        DeleteButton.IsEnabled = bridge.Settings.Profiles.Count > 1;
        if (!dirty) Show(Find(current));
    }

    private void ShowBusy()
    {
        Editor.IsEnabled = !bridge.Status.Busy;
        ApplyButton.IsEnabled = RevertButton.IsEnabled = dirty && !bridge.Status.Busy;
        BusyInfo.IsOpen = bridge.Status.Busy;
    }

    private void Show(Profile profile)
    {
        loading = true;
        NameBox.Text = profile.Name;
        SingleSwitch.IsOn = profile.Single;
        FractionalSwitch.IsOn = profile.Fractional;
        for (int i = 0; i < power.Length; i++) power[i].Value = (double)profile.Power[i];
        for (int i = 0; i < brake.Length; i++) brake[i].Value = profile.Brake[i];
        foreach (var row in rows) row.Value.Show(profile.Mappings[row.Key]);
        loading = false;
        SetDirty(false);
    }

    private Profile ReadProfile()
    {
        double[] powerValues = power.Select(ReadNotch).ToArray(), brakeValues = brake.Select(ReadNotch).ToArray();
        if (powerValues.Concat(brakeValues).Any(double.IsNaN)) throw new InvalidOperationException("모든 노치의 출력값을 숫자로 입력하세요.");
        if (powerValues.Any(x => x is < 0 or > 4) || brakeValues.Any(x => x is < 0 or > 9)) throw new InvalidOperationException("역행 출력은 0~4, 제동 출력은 0~9로 입력하세요.");
        if (brakeValues.Any(x => x != Math.Truncate(x))) throw new InvalidOperationException("제동 출력은 정수로 입력하세요.");
        var profile = new Profile
        {
            Name = NameBox.Text.Trim(), Single = SingleSwitch.IsOn, Fractional = FractionalSwitch.IsOn,
            Power = powerValues.Select(x => (decimal)x).ToArray(), Brake = brakeValues.Select(x => (int)x).ToArray(),
            Mappings = rows.ToDictionary(x => x.Key, x => x.Value.Read())
        };
        profile.Validate();
        if (bridge.Settings.Profiles.Any(x => x.Name == profile.Name && x.Name != current)) throw new InvalidOperationException("같은 이름의 프로필이 있습니다.");
        return profile;
    }

    private void MarkDirty() { if (!loading) SetDirty(true); }

    private void SetDirty(bool value)
    {
        dirty = value;
        DirtyText.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        ApplyButton.IsEnabled = RevertButton.IsEnabled = value && !bridge.Status.Busy;
    }

    private async System.Threading.Tasks.Task<bool> MayDiscardAsync() =>
        !dirty || await App.Window.ConfirmAsync("저장하지 않은 변경", "이 프로필의 변경 내용을 버릴까요?", "버리기");

    private async void OnProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || ProfileBox.SelectedItem is not string name || name == current) return;
        // The profiles can change while the question is open.
        if (await MayDiscardAsync() && Find(name) != null) { current = name; dirty = false; }
        DispatcherQueue.TryEnqueue(Refresh);
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (!await MayDiscardAsync()) return;
        int number = 1;
        while (Find("새 프로필 " + number) != null) number++;
        var profile = new Profile { Name = "새 프로필 " + number };
        string previous = current;
        dirty = false;
        current = profile.Name;
        if (bridge.Change(x => x.Profiles.Add(profile))) return;
        if (Find(current) == null) current = previous;
        Refresh();
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        string name = current;
        if (!await App.Window.ConfirmAsync("프로필 삭제", "'" + name + "' 프로필을 삭제할까요?", "삭제")) return;
        // Refresh moves on to another profile once this one is gone, and keeps the edits if it is not.
        bridge.Change(x =>
        {
            if (x.Profiles.Count < 2) return;
            x.Profiles.RemoveAll(profile => profile.Name == name);
            if (x.ProfileName == name) x.ProfileName = x.Profiles[0].Name;
        });
    }

    private void OnApply(object sender, RoutedEventArgs e) => bridge.Try(() =>
    {
        var profile = ReadProfile();
        string previous = current;
        dirty = false;
        current = profile.Name;
        bool saved = bridge.Change(x =>
        {
            x.Profiles[x.Profiles.FindIndex(old => old.Name == previous)] = profile;
            if (x.ProfileName == previous) x.ProfileName = profile.Name;
        });
        if (saved) App.Window.Notify("'" + profile.Name + "' 프로필을 저장했습니다.");
        else { current = Find(profile.Name) != null ? profile.Name : previous; SetDirty(true); }
    });

    private void OnRevert(object sender, RoutedEventArgs e) => Show(Find(current));
    private void OnEdited(object sender, RoutedEventArgs e) => MarkDirty();
    private void OnNameChanged(object sender, TextChangedEventArgs e) { if (NameBox.Text != current) MarkDirty(); }

    private void OnFractionalChanged(object sender, RoutedEventArgs e)
    {
        foreach (var box in power) box.SmallChange = FractionalSwitch.IsOn ? 0.1 : 1;
        MarkDirty();
    }
}
