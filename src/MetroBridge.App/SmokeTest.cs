using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using MetroBridge.App.Services;
using MetroBridge.Jrets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace MetroBridge.App;

/// <summary>
/// MetroBridge.exe --smoke [folder] [--language code] opens every page with a simulated controller and exits with 0 when nothing failed.
/// It uses temporary settings and no real device, port or driver. With a folder it also saves a picture of each page.
/// </summary>
internal static class SmokeTest
{
    public static readonly string Temporary = Path.Combine(Path.GetTempPath(), "metrobridge-smoke-" + Guid.NewGuid().ToString("N"));
    private static readonly SimulatedController Controller = new();
    public static string Failure;

    private sealed partial class SimulatedController : IController
    {
        private static readonly Calibration Measured = Calibration.MeasuredHid("simulated");
        private long pattern = (long)Measured.Neutral.Value;
        public string Identity => "simulated";
        public override string ToString() => "SLPH-00051 / JC-PS101USV (HID) [0]";
        public void Move(params string[] positions) => Interlocked.Exchange(ref pattern,
            (long)positions.Aggregate(Measured.Neutral.Value, (value, name) => value ^ Measured.Samples[name] ^ Measured.Neutral.Value));
        public Snapshot Read() { Thread.Sleep(8); return Snapshot.FromHid(BitConverter.GetBytes(Interlocked.Read(ref pattern))); }
        public void Dispose() { }
    }

    private sealed partial class NullOutput : IOutput, IJretsPad
    {
        public void Write(string message) => Protocol.Validate(message);
        public void Send(NotchCommand command, JretsAction actions) { }
        public void Dispose() { }
    }

    private sealed partial class SimulatedPort : IGamePort
    {
        public static volatile string Number;
        public static volatile GamePortState Use;
        public string Name => Number;
        public GamePortState State => Use;
        public void Check() { }
        public void Write(string frame) => Protocol.Validate(frame);
        public void Dispose() { }
    }

    public static BridgeService CreateBridge() => new(Temporary,
        settings => new BridgeHost(settings, () => new IController[] { Controller }, port => new NullOutput(), () => new NullOutput(), () => true, () => new SimulatedPort()));

    // Holds the settings in memory, so that the test never changes those of the computer.
    private sealed partial class SimulatedHidHide : IHidHideControl
    {
        public readonly Dictionary<HidHideItem, byte[]> Values = new()
        {
            [HidHideItem.Applications] = MultiString.Encode(new[] { @"\Device\HarddiskVolume1\Other.exe" }), [HidHideItem.Devices] = [0, 0],
            [HidHideItem.Active] = [0], [HidHideItem.Inverse] = [0]
        };
        public byte[] Read(HidHideItem item) => Values[item];
        public void Write(HidHideItem item, byte[] value) => Values[item] = value;
        public void Dispose() { }
    }

    private static readonly SimulatedHidHide HidHide = new();

    public static HidHideSetup CreateHidHide() => new(() => HidHide, () => @"\Device\HarddiskVolume1\MetroBridge.exe", () => new[] { @"HID\SIMULATED" }, () => false);

    public static async Task RunAsync(MainWindow window, string folder)
    {
        try
        {
            if (folder != null) Directory.CreateDirectory(folder);
            var bridge = App.Bridge;
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                window.RootElement.RequestedTheme = theme;
                foreach (string page in MainWindow.Pages.Keys) await ShowAsync(window, page, folder, theme + "-" + page);
            }

            var size = window.AppWindow.Size;
            double scale = window.RootElement.XamlRoot.RasterizationScale;
            window.AppWindow.Resize(new((int)(MainWindow.MinimumWidth * scale), size.Height));
            foreach (string page in MainWindow.Pages.Keys) await ShowAsync(window, page, folder, "Narrow-" + page);
            window.AppWindow.Resize(size);

            var applications = HidHide.Values[HidHideItem.Applications];
            App.HidHide.Check();
            Require(HidHide.Values[HidHideItem.Active][0] == 0, "HidHide left alone until asked");
            // Without the message of TurnOn, which would keep its language for a few seconds.
            App.Prefer(x => x.HidHide = true);
            App.HidHide.Check();
            Require(App.HidHide.Result.State == HidHideState.Ready && HidHide.Values[HidHideItem.Active][0] == 1, "HidHide setup");
            await CheckLanguagesAsync(window, folder);

            Require(bridge.Buttons["A"] == JretsAction.EbReset && bridge.Buttons["START"] == JretsAction.AlarmContinuation, "default JRETS buttons");
            bridge.Change(x => x.Port = "COM10");
            await Until(() => bridge.Status.View.NeedsPowerSync, "simulated input");
            await Task.Delay(300);
            bridge.Host.SynchronizeP0();
            await Until(() => bridge.Status.View.PowerIndex == 0, "P0 synchronization");
            Require(bridge.Connect(), "Hmmsim connection");
            Controller.Move("P1");
            await Until(() => bridge.Status.View.PowerIndex == 1, "P1");
            Controller.Move("P2", "B3", "A");
            await Until(() => bridge.Status.View.LastFrame.Contains("HLpS=On,Klaxon=Off,HLpDS=Off,ADS=AC,ELBCOS=Normal,PowerNotch=1.8,BrakeNotch=3"), "Hmmsim frame");
            await ShowAsync(window, "Drive", folder, "Connected-Hmmsim");
            await ShowAsync(window, "Profiles", folder, "Connected-Profiles");
            bridge.Disconnect();
            await Until(() => !bridge.Status.Busy, "Hmmsim disconnection");

            await CheckBuiltInPortAsync(window, folder);

            bridge.Change(x => x.Target = GameTarget.Jrets);
            Controller.Move("B8");
            await ShowAsync(window, "Drive", folder, "Idle-Jrets");
            Require(bridge.Connect(), "JRETS connection");
            await Until(() => bridge.Status.Connected, "virtual pad");
            await Task.Delay(300);
            Controller.Move("B8", "SELECT", "START");
            await Until(() => bridge.Status.View.Synchronized, "JRETS synchronization");
            Controller.Move("P1", "B8");
            await Until(() => bridge.Status.View.OutputPower == "P1", "JRETS notch");
            await ShowAsync(window, "Drive", folder, "Connected-Jrets");
            bridge.Disconnect();
            await Until(() => !bridge.Status.Busy, "JRETS disconnection");

            // Last, because the messages would cover the pictures.
            Require(App.HidHide.TurnOff(true) && App.HidHide.Result == null, "HidHide turned off");
            Require(HidHide.Values[HidHideItem.Applications].SequenceEqual(applications), "HidHide entries removed");
            CheckSettingsFiles(bridge);
            await ShowAsync(window, "Settings", folder, "Message");
        }
        catch (Exception e) { Failure ??= e.ToString(); }
        if (Failure != null)
        {
            Console.Error.WriteLine(Failure);
            if (folder != null) File.WriteAllText(Path.Combine(folder, "failure.txt"), Failure);
        }
        App.Bridge.Stop();
        try { Directory.Delete(Temporary, true); }
        catch (IOException) { }
        Environment.Exit(Failure == null ? 0 : 1);
    }

    // The instructions change with what the game does with the port.
    private static async Task CheckBuiltInPortAsync(MainWindow window, string folder)
    {
        var bridge = App.Bridge;
        bridge.Change(x => x.Port = BuiltInPort.Setting);
        Controller.Move("P1");
        await ShowAsync(window, "Drive", folder, "Port-Preparing");
        Require(Texts(window.RootElement).Contains(Strings.Current.Get("drive.port.preparing")), "built-in port without a name");
        foreach (var (number, use, key) in new[]
        {
            ("COM4", GamePortState.Waiting, "drive.port.choose"), ("COM14", GamePortState.Waiting, "drive.port.range"),
            ("COM4", GamePortState.Stalled, "drive.port.stalled"), ("COM4", GamePortState.Open, "drive.port.open")
        })
        {
            (SimulatedPort.Number, SimulatedPort.Use) = (number, use);
            await Until(() => bridge.Status.View.PortName == number && bridge.Status.View.PortState == use, key);
            await ShowAsync(window, "Drive", folder, key);
            Require(Texts(window.RootElement).Contains(Strings.Current.Format(key, ("port", number))), key);
        }
        SimulatedPort.Use = GamePortState.Waiting;
        Require(bridge.Connect(), "built-in port connection");
        await Until(() => bridge.Status.Connected, "built-in port connected");
        await ShowAsync(window, "Drive", folder, "Port-Connected-Waiting");
        Require(Texts(window.RootElement).Contains(Strings.Current.Get("drive.status.game.title")), "waiting for the game");
        SimulatedPort.Use = GamePortState.Open;
        await Until(() => bridge.Status.View.PortState == GamePortState.Open, "opened by the game");
        await ShowAsync(window, "Drive", folder, "Port-Connected-Open");
        Require(Texts(window.RootElement).Contains(Strings.Current.Get("drive.status.sending.hmmsim")), "sending through the built-in port");
        bridge.Disconnect();
        await Until(() => !bridge.Status.Busy, "built-in port disconnection");
        bridge.Change(x => x.Port = "COM10");
    }

    // Every page is open by now, so this also covers text that was shown before the language changed.
    private static async Task CheckLanguagesAsync(MainWindow window, string folder)
    {
        string before = App.Strings.Language;
        foreach (string language in App.Strings.Catalog.Languages.Select(x => x.Locale))
        {
            App.SetLanguage(language);
            Require(Preferences.Load(Path.Combine(Temporary, Preferences.FileName)).Language == language, "saved language");
            foreach (string page in MainWindow.Pages.Keys)
            {
                await ShowAsync(window, page, folder, "Language-" + language + "-" + page);
                string[] foreign = Texts(window.RootElement).Where(text => IsForeign(text, language)).ToArray();
                Require(foreign.Length == 0, language + " " + page + " shows " + string.Join(" | ", foreign));
            }
        }
        App.SetLanguage(before);
    }

    private static bool IsForeign(string text, string language)
    {
        if (App.Strings.Catalog.Languages.Any(x => x.DisplayName == text)) return false;
        bool korean = text.Any(x => x is >= '가' and <= '힣'), kana = text.Any(x => x is >= 'ぁ' and <= 'ヿ' and not '・');
        return korean && language != "ko-KR" || kana && language != "ja-JP" || App.Strings.Catalog.Languages[0].Strings.ContainsKey(text);
    }

    private static IEnumerable<string> Texts(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            // The event log keeps the language it was written in.
            if (child is TextBox { IsReadOnly: true } or UIElement { Visibility: Visibility.Collapsed }) continue;
            if (child is TextBlock { Text.Length: > 0 } block) yield return block.Text;
            foreach (string text in Texts(child)) yield return text;
        }
    }

    private static void CheckSettingsFiles(BridgeService bridge)
    {
        string exported = Path.Combine(Temporary, "exported.json"), other = Path.Combine(Temporary, "other.json"), saved = Path.Combine(Temporary, "settings.json");
        bridge.Change(x => x.Interval = 90);
        Require(bridge.Export(exported), "export");
        new ButtonMapping { ["A"] = JretsAction.EbReset }.Save(other);
        string before = File.ReadAllText(saved);
        Require(!bridge.Import(other), "import of another file is refused");
        Require(bridge.Settings.Interval == 90 && bridge.Settings.Port == "COM10" && File.ReadAllText(saved) == before, "settings kept after a refused import");
        bridge.Change(x => x.Interval = 80);
        Require(bridge.Import(exported), "import");
        Require(bridge.Settings.Interval == 90 && File.ReadAllText(saved) == before, "imported settings");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("Smoke test failed: " + description);
    }

    private static async Task Until(Func<bool> condition, string description)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Require(condition(), description);
    }

    private static async Task ShowAsync(MainWindow window, string page, string folder, string name)
    {
        window.Navigate(page);
        await Task.Delay(folder == null ? 150 : 450);
        if (folder == null) return;
        // A busy computer may not have drawn the page yet.
        for (int i = 0; i < 5; i++) await NextFrameAsync();
        var image = new RenderTargetBitmap();
        await image.RenderAsync(window.RootElement);
        byte[] pixels = (await image.GetPixelsAsync()).ToArray();
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)image.PixelWidth, (uint)image.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
    }

    private static async Task NextFrameAsync()
    {
        var drawn = new TaskCompletionSource();
        void OnRendering(object sender, object e) => drawn.TrySetResult();
        CompositionTarget.Rendering += OnRendering;
        try { await drawn.Task; }
        finally { CompositionTarget.Rendering -= OnRendering; }
    }
}
