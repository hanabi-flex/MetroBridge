using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DevWinUI;
using MetroBridge.App.Pages;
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

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        AppTitleBar.Subtitle = Environment.IsPrivilegedProcess ? "관리자" : "";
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

    public void Navigate(string tag)
    {
        Navigation.SelectedItem = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>().First(x => (string)x.Tag == tag);
    }

    public void Notify(string message, GrowlCardSeverity severity = GrowlCardSeverity.Success)
    {
        if (!Notifications.IsLoaded) return;
        Notifications.Show(new GrowlOptions
        {
            Title = severity == GrowlCardSeverity.Error ? "오류" : "MetroBridge", Message = message, Severity = severity, Width = 380,
            AutoClose = GrowlCardAutoClose.All, AutoCloseDuration = TimeSpan.FromSeconds(severity == GrowlCardSeverity.Error ? 10 : 4)
        });
    }

    public void Close(bool confirmed)
    {
        closing = confirmed;
        Close();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string accept)
    {
        // Only one dialog can be open; a second question counts as declined.
        if (asking) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = title, Content = message,
            PrimaryButtonText = accept, CloseButtonText = "취소", DefaultButton = ContentDialogButton.Primary
        };
        asking = true;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary; }
        finally { asking = false; }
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
