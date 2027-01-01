using System;
using System.IO;
using System.Linq;
using DevWinUI;
using MetroBridge.App.Services;
using Microsoft.UI.Xaml;

namespace MetroBridge.App;

public partial class App : Application
{
    public static BridgeService Bridge { get; private set; }
    public static ThemeService Theme { get; private set; }
    public static MainWindow Window { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (sender, e) =>
        {
            e.Handled = true;
            SmokeTest.Failure ??= e.Exception?.ToString() ?? e.Message;
            Bridge?.Report(e.Message);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs launch)
    {
        string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        bool smoke = args.Contains("--smoke");
        bool connect = args.Contains(BridgeService.ConnectArgument);
        if (!smoke && !SingleInstance.Acquire(connect)) Environment.Exit(0);
        // An elevated copy may run as another administrator, so it is told where the settings are.
        string directory = args.SkipWhile(x => x != BridgeService.DataArgument).Skip(1).FirstOrDefault()
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetroBridge");
        Bridge = smoke ? SmokeTest.CreateBridge() : new BridgeService(directory);
        Theme = new ThemeService();
        // Windows 10 has no Mica; the window paints its own solid background.
        Theme.ConfigureBackdrop(false);
        if (smoke) Theme.ConfigureAutoSave(false);
        Window = new MainWindow();
        Theme.Initialize(Window);
        Window.NotificationsReady += () =>
        {
            Bridge.ReportStartupFailures();
            if (!smoke && (connect || Bridge.CanConnectAutomatically)) Bridge.Connect();
        };
        Bridge.Start(Window.DispatcherQueue);
        Window.Activate();
        if (smoke) _ = SmokeTest.RunAsync(Window, args.SkipWhile(x => x != "--smoke").Skip(1).FirstOrDefault());
    }
}
