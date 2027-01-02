using System;
using System.Linq;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace MetroBridge.App.Pages;

public sealed partial class SettingsPage : Page
{
    private sealed record LanguageChoice(string Language, string Name) { public override string ToString() => Name; }

    private readonly BridgeService bridge = App.Bridge;
    private bool loading;

    public SettingsPage()
    {
        loading = true;
        InitializeComponent();
        loading = false;
        AboutCard.Header = "MetroBridge " + App.Version.ToString(3);
        RepositoryLink.NavigateUri = Updates.Repository;
        ShowLanguages();
        Strings.PropertyChanged += (sender, e) =>
        {
            ShowLanguages();
            ShowHidHide();
            DispatcherQueue.TryEnqueue(() => DrivePage.Reselect(ThemeBox));
        };
        bridge.SettingsChanged += Show;
        bridge.StatusUpdated += ShowBusy;
        App.HidHide.Changed += ShowHidHide;
        Loaded += (sender, e) => { Show(); ShowHidHide(); ShowBusy(); };
    }

    public Strings Strings => App.Strings;

    private void ShowLanguages()
    {
        bool wasLoading = loading;
        loading = true;
        var languages = Strings.Catalog.Languages.Select(x => new LanguageChoice(x.Locale, x.DisplayName))
            .Prepend(new LanguageChoice(Strings.SystemLanguage, Strings.Get("settings.language.system"))).ToList();
        LanguageBox.ItemsSource = languages;
        LanguageBox.SelectedItem = languages.Find(x => x.Language == Strings.Language);
        loading = wasLoading;
    }

    private void Show()
    {
        loading = true;
        UpdateSwitch.IsOn = App.Preferences.CheckUpdates;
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

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        // The list is rebuilt in the new language, which must wait until the list has finished this change.
        if (!loading && LanguageBox.SelectedItem is LanguageChoice choice) DispatcherQueue.TryEnqueue(() => App.SetLanguage(choice.Language));
    }

    private void OnUpdateChanged(object sender, RoutedEventArgs e)
    {
        if (!loading) App.Prefer(x => x.CheckUpdates = UpdateSwitch.IsOn);
    }

    private void ShowHidHide()
    {
        bool wasLoading = loading;
        loading = true;
        HidHideSwitch.IsOn = App.Preferences.HidHide;
        string status = App.HidHide.Status;
        HidHideCard.Description = Strings.Get("settings.hidhide.desc") + (status.Length > 0 ? "\n" + status : "");
        loading = wasLoading;
    }

    private async void OnHidHideChanged(object sender, RoutedEventArgs e)
    {
        if (loading || HidHideSwitch.IsOn == App.Preferences.HidHide) return;
        if (HidHideSwitch.IsOn)
        {
            if (await App.Window.ConfirmAsync(Strings.Get("settings.hidhide.ask.title"), Strings.Get("settings.hidhide.ask.body"), Strings.Get("settings.hidhide.ask.accept")))
                App.HidHide.TurnOn();
        }
        else
        {
            App.HidHide.TurnOff(!App.Preferences.HidHideEntries.IsEmpty && await App.Window.ConfirmAsync(Strings.Get("settings.hidhide.remove.title"),
                Strings.Get("settings.hidhide.remove.body"), Strings.Get("settings.hidhide.remove.accept"), Strings.Get("common.button.keep")));
        }
        ShowHidHide();
    }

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
        if (file != null && bridge.Export(file.Path)) App.Window.Notify(Strings.Get("settings.file.exported"));
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        var file = await picker.PickSingleFileAsync();
        if (file != null && bridge.Import(file.Path)) App.Window.Notify(Strings.Get("settings.file.imported"));
    }
}
