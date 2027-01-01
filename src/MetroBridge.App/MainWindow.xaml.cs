using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DevWinUI;
using MetroBridge.App.Pages;
using MetroBridge.App.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace MetroBridge.App;

public sealed partial class MainWindow : Window
{
    public const int MinimumWidth = 640;
    public static readonly IReadOnlyDictionary<string, Type> Pages = new Dictionary<string, Type>
    {
        ["Drive"] = typeof(DrivePage), ["Profiles"] = typeof(ProfilesPage), ["Jrets"] = typeof(JretsPage),
        ["Calibration"] = typeof(CalibrationPage), ["Diagnostics"] = typeof(DiagnosticsPage), ["Settings"] = typeof(SettingsPage)
    };

    private bool closing, asking;
    private ContentDialog notice;

    public MainWindow()
    {
        InitializeComponent();
        // Text without a style inherits this.
        PageFrame.FontFamily = Notifications.FontFamily = AppFont.Family;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        ShowLanguage();
        Strings.PropertyChanged += (sender, e) => ShowLanguage();
        Root.Loaded += OnLoaded;
        Notifications.Loaded += (sender, e) => NotificationsReady?.Invoke();
        AppWindow.Closing += async (sender, e) =>
        {
            if (MayClose == null || closing) return;
            e.Cancel = true;
            if (await MayClose()) Close(true);
        };
        Closed += (sender, e) =>
        {
            // Removing the virtual controller can take a while, so hide the window first.
            AppWindow.Hide();
            App.Bridge.Stop();
        };
        App.Bridge.Failed += message => Notify(message, GrowlCardSeverity.Error);
        Navigate("Drive");
    }

    /// <summary>Raised once messages can be shown.</summary>
    public event Action NotificationsReady;
    /// <summary>Asks about unsaved edits. Null while no page can have any.</summary>
    public Func<Task<bool>> MayClose { get; set; }
    public FrameworkElement RootElement => Root;
    public Strings Strings => App.Strings;

    public void Navigate(string tag)
    {
        Navigation.SelectedItem = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>().First(x => (string)x.Tag == tag);
    }

    public void Notify(string message, GrowlCardSeverity severity = GrowlCardSeverity.Success)
    {
        if (!Notifications.IsLoaded) return;
        Notifications.Show(new GrowlOptions
        {
            Title = severity == GrowlCardSeverity.Error ? Strings.Get("common.error.title") : "MetroBridge", Message = message, Severity = severity, Width = 380,
            AutoClose = GrowlCardAutoClose.All, AutoCloseDuration = TimeSpan.FromSeconds(severity == GrowlCardSeverity.Error ? 10 : 4)
        });
    }

    public void Close(bool confirmed)
    {
        closing = confirmed;
        Close();
    }

    /// <summary>Only one dialog can be open; a second question counts as declined. The update notice gives way to a question.</summary>
    public async Task<bool> ConfirmAsync(string title, string message, string accept, string decline = null)
    {
        if (notice != null)
        {
            notice.Hide();
            while (notice != null) await Task.Delay(20);
        }
        return !asking && await AskAsync(CreateDialog(title, message, accept, null, decline ?? Strings.Get("common.button.cancel"))) == ContentDialogResult.Primary;
    }

    public async Task ShowUpdateAsync(Release release)
    {
        // The dialog would cover the controls needed while driving.
        while (asking || App.Bridge.Status.Busy) await Task.Delay(500);
        notice = CreateDialog(Strings.Get("update.title"),
            Strings.Format("update.body", ("latest", release.Version), ("current", App.Version.ToString(3))),
            Strings.Get("update.open"), Strings.Get("update.skip"), Strings.Get("update.later"));
        ContentDialogResult answer;
        try { answer = await AskAsync(notice); }
        finally { notice = null; }
        if (answer == ContentDialogResult.Primary)
            App.Bridge.Try(() => { using var process = Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true }); });
        else if (answer == ContentDialogResult.Secondary) App.Prefer(x => x.SkippedVersion = release.Version.ToString());
    }

    private ContentDialog CreateDialog(string title, string message, string primary, string secondary, string close) => new()
    {
        XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Language = Root.Language, FontFamily = AppFont.Family, Title = title,
        Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = primary, SecondaryButtonText = secondary ?? "", CloseButtonText = close, DefaultButton = ContentDialogButton.Primary
    };

    private async Task<ContentDialogResult> AskAsync(ContentDialog dialog)
    {
        asking = true;
        try { return await dialog.ShowAsync(); }
        finally { asking = false; }
    }

    private void ShowLanguage()
    {
        // Korean, Chinese and Japanese draw some of the same characters differently.
        Root.Language = Strings.Locale;
        AppTitleBar.Subtitle = Environment.IsPrivilegedProcess ? Strings.Get("app.title.admin") : "";
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        double scale = Root.XamlRoot.RasterizationScale;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var size = new SizeInt32(Math.Min((int)(1180 * scale), area.Width), Math.Min((int)(860 * scale), area.Height));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(MinimumWidth * scale);
            presenter.PreferredMinimumHeight = (int)(480 * scale);
        }
    }

    private void OnPaneToggle(TitleBar sender, object args) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    private void OnNavigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag) PageFrame.Navigate(Pages[tag]);
    }
}
