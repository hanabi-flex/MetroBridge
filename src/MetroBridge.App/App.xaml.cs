using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DevWinUI;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Globalization;

namespace MetroBridge.App;

public partial class App : Application
{
    private const string SmokeArgument = "--smoke", LanguageArgument = "--language";
    private readonly string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();
    private readonly bool smoke;
    private static string directory;

    public static BridgeService Bridge { get; private set; }
    public static HidHideService HidHide { get; private set; }
    public static ThemeService Theme { get; private set; }
    public static MainWindow Window { get; private set; }
    public static Preferences Preferences { get; private set; }
    public static Strings Strings => Strings.Current;
    public static Version Version => typeof(App).Assembly.GetName().Version;

    public App()
    {
        smoke = args.Contains(SmokeArgument);
        // An elevated copy may run as another administrator, so it is told where the settings are.
        directory = smoke ? SmokeTest.Temporary : ArgumentAfter(BridgeService.DataArgument)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetroBridge");
        Preferences = Preferences.Load(Path.Combine(directory, Preferences.FileName));
        // The installed edition cannot be changed, so languages can also be added next to the settings.
        var catalog = LanguageCatalog.Load(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath), "lang"), Path.Combine(directory, "lang"));
        Strings.Current = new Strings(catalog, FindDisplayLanguage(), smoke && ArgumentAfter(LanguageArgument) is { } language ? language : Preferences.Language);
        ApplyControlLanguage();
        InitializeComponent();
        UnhandledException += (sender, e) =>
        {
            e.Handled = true;
            SmokeTest.Failure ??= e.Exception?.ToString() ?? e.Message;
            Bridge?.Report(e.Message);
        };
    }

    /// <summary>Changes a preference and saves it. The change also applies when it cannot be saved.</summary>
    public static void Prefer(Action<Preferences> change)
    {
        change(Preferences);
        Bridge.Try(() => Preferences.Save(Path.Combine(directory, Preferences.FileName)));
    }

    public static void SetLanguage(string language)
    {
        Strings.SetLanguage(language);
        ApplyControlLanguage();
        Prefer(x => x.Language = Strings.Language);
        // Settings cannot change while connected. The names then follow at the next start.
        if (!Bridge.Status.Busy) Bridge.TranslateDefaultNames();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs launch)
    {
        bool connect = args.Contains(BridgeService.ConnectArgument);
        if (!smoke && !SingleInstance.Acquire(connect)) Environment.Exit(0);
        AppFont.Apply(Resources);
        Bridge = smoke ? SmokeTest.CreateBridge() : new BridgeService(directory);
        HidHide = new HidHideService(Bridge, smoke ? SmokeTest.CreateHidHide() : HidHideSetup.Create());
        Theme = new ThemeService();
        // Windows 10 has no Mica; the window paints its own solid background.
        Theme.ConfigureBackdrop(false);
        if (smoke) Theme.ConfigureAutoSave(false);
        Window = new MainWindow();
        HidHide.Informed += message => Window.Notify(message);
        Theme.Initialize(Window);
        Window.NotificationsReady += () =>
        {
            Bridge.ReportStartupFailures();
            HidHide.Announce();
            if (smoke) return;
            if (connect || Bridge.CanConnectAutomatically) Bridge.Connect();
            // The copy that this one replaced has already asked.
            if (!connect) _ = CheckForUpdateAsync();
        };
        Bridge.TranslateDefaultNames();
        // Before the first search, because a new version may not open the adapter until it is allowed.
        HidHide.Check();
        // An adapter on another USB port is a new device for HidHide.
        Bridge.Host.DevicesChanged += () => Window.DispatcherQueue.TryEnqueue(() => { HidHide.Check(); HidHide.Announce(); });
        Bridge.Start(Window.DispatcherQueue);
        Window.Activate();
        if (smoke) _ = SmokeTest.RunAsync(Window, args.SkipWhile(x => x != SmokeArgument).Skip(1).FirstOrDefault(x => !x.StartsWith("--") && x != ArgumentAfter(LanguageArgument)));
    }

    private static async Task CheckForUpdateAsync()
    {
        if (!Preferences.CheckUpdates) return;
        try
        {
            var release = await Updates.FindNewerAsync(Version);
            if (release != null && release.Version.ToString() != Preferences.SkippedVersion) await Window.ShowUpdateAsync(release);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            // Being offline is not worth a message.
            Bridge.Log.Append(Strings.Format("update.failed", ("reason", e.Message)));
        }
    }

    // Affects text that belongs to the controls, such as context menus. Controls that are already open keep theirs.
    private static void ApplyControlLanguage()
    {
        try { ApplicationLanguages.PrimaryLanguageOverride = Strings.Locale; }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.COMException) { }
    }

    // Windows remembers the language chosen below for the installed edition, and the current culture then follows it.
    private static CultureInfo FindDisplayLanguage()
    {
        const int Unspecified = 0x1000;
        int id = GetUserDefaultUILanguage();
        try { return id is 0 or Unspecified ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(id); }
        catch (CultureNotFoundException) { return CultureInfo.CurrentUICulture; }
    }

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll")]
    private static partial ushort GetUserDefaultUILanguage();

    private string ArgumentAfter(string name) => args.SkipWhile(x => x != name).Skip(1).FirstOrDefault();
}
