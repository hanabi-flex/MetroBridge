using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MetroBridge;

/// <summary>Runs the cases from docs/DRIVERS.md with the real driver and reports what a program at the COM port sees.</summary>
internal static class GamePortDiagnostic
{
    private static readonly BlockingCollection<string> lines = [];
    private static bool passed = true;

    /// <summary>MetroBridge.Tests.exe port ...</summary>
    public static int Main(string[] arguments)
    {
        var writer = new Thread(() => { foreach (string line in lines.GetConsumingEnumerable()) Console.WriteLine(line); }) { IsBackground = true };
        writer.Start();
        Strings.Current = new Strings(LanguageTests.Shipped(), System.Globalization.CultureInfo.InvariantCulture, "en-US");
        int result;
        try { result = Command(arguments); }
        catch (Exception e)
        {
            Log($"failed: {e.GetType().Name}: {e.Message}");
            result = 1;
        }
        lines.CompleteAdding();
        writer.Join(2000);
        return result;
    }

    private static int Command(string[] arguments)
    {
        switch (arguments.FirstOrDefault())
        {
            case "info": Info(); return 0;
            case "serve": Serve(Option(arguments, "--interval", 100), Option(arguments, "--seconds", 30)); return 0;
            case "read" when arguments.Length > 1: Read(arguments[1], Option(arguments, "--seconds", 10)); return 0;
            case "test":
                Console.CancelKeyPress += (_, _) => Clear();
                return Run(arguments[1..]) ? 0 : 1;
            case "cleanup": Cleanup(); return 0;
            default:
                Console.WriteLine("""
                    port info                                         lists the connected virtual devices; changes nothing
                    port serve [--interval ms] [--seconds s]          plugs the built-in port in and sends numbered frames
                    port read COMx [--seconds s]                      opens a port as the game does and shows the frames
                    port test [read cancel pause unplug held break crash program]  plugs the port in and runs the named cases, or all
                    port cleanup                                      removes what a crashed MetroBridge left in the driver
                    """);
                return 2;
        }
    }

    /// <summary>Does not wait for the console, which stops while somebody selects text in it. The driver would wait as well.</summary>
    public static void Log(string text) { if (!lines.IsAddingCompleted) lines.Add(text.Length == 0 ? "" : $"[{DateTime.Now:HH:mm:ss.fff}] {text}"); }

    private static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    private static int Option(string[] arguments, string name, int fallback)
    {
        int at = Array.IndexOf(arguments, name);
        return at < 0 ? fallback : int.Parse(arguments[at + 1]);
    }

    private static void Info()
    {
        using var controller = UsbipController.Open();
        Log($"administrator: {Elevated}");
        Log($"controller: {controller.Path}");
        var devices = controller.Devices();
        Log($"the driver accepted the request; {devices.Count} device(s) connected");
        foreach (var device in devices) Log($"  {device}");
        Log($"ports: {string.Join(' ', SerialPort.GetPortNames())}; built-in: {BuiltInPort.CurrentName ?? "-"}");
    }

    private static void Cleanup()
    {
        // Fails while MetroBridge runs, whose connection must stay.
        using var reserved = new UsbipServer(new SerialDevice(CdcDescriptors.Serial, Log), UsbipServer.DefaultPort, Log);
        Clear();
    }

    private static void Clear()
    {
        using var controller = UsbipController.Open();
        Log($"disconnected: {controller.Detach(UsbipServer.DefaultPort)}, stopped attempts: {controller.StopAttempts(UsbipServer.DefaultPort)}");
    }

    private static void Serve(int interval, int seconds)
    {
        using var port = new VirtualPort(Log);
        port.Plug();
        Log($"{WaitForName(30) ?? "no COM port"} is ready");
        var time = Stopwatch.StartNew();
        for (int number = 0; time.Elapsed.TotalSeconds < seconds; Thread.Sleep(interval)) port.Device.Offer(NumberedFrames.Numbered(number++));
    }

    /// <summary>Shows the frames that MetroBridge sends, each time they change.</summary>
    private static void Read(string name, int seconds)
    {
        using var port = OpenPort(name);
        Log($"{name} opened at 115200 8N1, DSR {port.DsrHolding}, DCD {port.CDHolding}");
        var rest = new StringBuilder();
        int frames = 0, damaged = 0;
        string last = null;
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds;)
        {
            try { rest.Append(ReadSome(port)); }
            catch (TimeoutException) { continue; }
            string[] parts = rest.ToString().Split(';');
            rest.Clear().Append(parts[^1]);
            foreach (string part in parts[..^1])
            {
                frames++;
                try { Protocol.Validate(part + ";"); }
                catch (FormatException) { damaged++; }
                if (part != last) Log(part);
                last = part;
            }
        }
        Log($"{frames} frames, {damaged} damaged");
    }

    private static string WaitForName(int seconds)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds; Thread.Sleep(20))
            if (BuiltInPort.CurrentName is { } name) return name;
        return null;
    }

    private static SerialPort OpenPort(string name)
    {
        var port = new SerialPort(name, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 200, DtrEnable = true };
        port.Open();
        return port;
    }

    private static string ReadSome(SerialPort port)
    {
        var buffer = new byte[4096];
        return Encoding.ASCII.GetString(buffer, 0, port.Read(buffer, 0, buffer.Length));
    }

    /// <summary>
    /// Runs the named cases, or all of them. There is only one virtual device, so two runs at the same time would disturb
    /// each other.
    /// </summary>
    private static bool Run(string[] cases)
    {
        Log($"administrator: {Elevated}");
        string name = null;
        foreach (string item in cases.Length > 0 ? cases : ["read", "cancel", "pause", "unplug", "held", "break", "crash", "program"])
        {
            if (item == "program") { name = Program(name) ?? name; continue; }
            using var port = new VirtualPort(Log);
            name = Connect(port, name);
            if (name == null) return false;
            switch (item)
            {
                case "read": Steady(port, name, 100, 10); Steady(port, name, 5, 5); Reopen(port, name); break;
                case "cancel": Cancel(port, name, 8); break;
                case "pause": SenderPause(port, name); ReaderPause(port, name, 100, 10); ReaderPause(port, name, 5, 8); break;
                case "unplug": Unplug(port, name); Connect(port, name); Steady(port, name, 100, 3); break;
                case "held": Held(port, name); break;
                case "break": ServerLost(port, name); break;
                case "crash": port.Dispose(); WaitUntilGone(name, "after the end"); Crash(name); break;
                default: throw new ArgumentException($"unknown case {item}");
            }
        }
        WaitUntilGone(name, "after the end");
        using (var controller = UsbipController.Open())
            Check("nothing is left in the driver", controller.Devices().All(x => x.Service != UsbipServer.DefaultPort.ToString()) && controller.StopAttempts(UsbipServer.DefaultPort) == 0);
        Log(passed ? "All cases passed." : "Some cases FAILED.");
        return passed;
    }

    private static string Connect(VirtualPort port, string expected)
    {
        Title("connect");
        // Windows lists a port for a moment after it is gone, and that must not count as the new one.
        if (expected != null) WaitUntilGone(expected, "before connecting");
        var time = Stopwatch.StartNew();
        port.Plug();
        string name = WaitForName(60);
        Check($"{name} after {time.ElapsedMilliseconds} ms", name != null && (expected ?? name) == name);
        // Another program on this computer tries every new COM port for about a second. Until then opening it fails.
        if (name != null) WaitUntilFree(port);
        return name;
    }

    private static void WaitUntilFree(VirtualPort port)
    {
        var time = Stopwatch.StartNew();
        int tries = 0;
        for (var quiet = Stopwatch.StartNew(); quiet.ElapsedMilliseconds < 500 && time.Elapsed.TotalSeconds < 10; Thread.Sleep(5))
        {
            if (!port.Device.PortOpen) continue;
            tries++;
            while (port.Device.PortOpen && time.Elapsed.TotalSeconds < 10) Thread.Sleep(5);
            quiet.Restart();
        }
        Log($"other programs opened the port {tries} times in the first {time.ElapsedMilliseconds - 500} ms");
    }

    private static void Steady(VirtualPort port, string name, int interval, int seconds)
    {
        Title($"a frame every {interval} ms for {seconds} s");
        int replaced = port.Device.Replaced;
        using var sender = new Sender(port.Device, interval);
        using var serial = OpenPort(name);
        var check = new FrameCheck();
        var delays = new List<double>();
        check.Received = number => delays.Add(sender.Age(number));
        Receive(serial, check, seconds);
        delays.Sort();
        if (delays.Count > 0) Log($"delay: median {delays[delays.Count / 2]:0.00} ms, 99% {delays[delays.Count * 99 / 100]:0.00} ms, longest {delays[^1]:0.00} ms");
        Log($"line settings at the device: {port.Device.LineCoding}, DSR {serial.DsrHolding}, DCD {serial.CDHolding}");
        Check(check.ToString(), check is { Damaged: 0, Repeated: 0 } && check.Missing <= port.Device.Replaced - replaced && check.Good > seconds * 1000 / interval / 2 && port.Device.LineCoding == "115200 8N1");
    }

    /// <summary>
    /// Fills the buffer of usbser.sys again and again. Each time it cancels its read, which can cross a reply (issue 223). Every
    /// frame that went out has to arrive exactly once.
    /// </summary>
    private static void Cancel(VirtualPort port, string name, int seconds)
    {
        Title($"fill the buffer of Windows again and again for {seconds} s");
        var check = new FrameCheck();
        int sent = port.Device.Sent, resent = port.Device.Resent, rounds = 0;
        using var serial = OpenPort(name);
        using (new Sender(port.Device, 0))
        {
            for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds; rounds++)
            {
                for (var filling = Stopwatch.StartNew(); serial.BytesToRead < 12000 && filling.ElapsedMilliseconds < 500;) Thread.Sleep(1);
                while (serial.BytesToRead > 4000) check.Add(ReadSome(serial));
            }
        }
        Receive(serial, check, 1);
        sent = port.Device.Sent - sent;
        resent = port.Device.Resent - resent;
        Log($"{rounds} rounds, sent {sent}, of these {resent} again after a cancelled read");
        // The numbers say nothing about gaps here, because most frames are replaced while the buffer is full.
        Check($"{check.Good} good, {check.Damaged} damaged, {sent - resent - check.Good} lost", check.Damaged == 0 && check.Good == sent - resent && rounds > 10);
    }

    private static void Reopen(VirtualPort port, string name)
    {
        Title("close and open ten times while sending");
        using var sender = new Sender(port.Device, 20);
        int damaged = 0, empty = 0;
        for (int i = 0; i < 10; i++)
        {
            var check = new FrameCheck();
            using (var serial = OpenPort(name)) Receive(serial, check, 0.5);
            damaged += check.Damaged;
            if (check.Good == 0) empty++;
            Thread.Sleep(200);
            if (port.Device.PortOpen) { Check("the device noticed that the port was closed", false); return; }
        }
        Check($"damaged {damaged}, without frames {empty}", damaged + empty == 0);
    }

    private static void SenderPause(VirtualPort port, string name)
    {
        Title("no frames for 5 s");
        using var sender = new Sender(port.Device, 50);
        using var serial = OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 2);
        sender.Paused = true;
        Receive(serial, check, 0.5);
        int before = check.Good;
        Receive(serial, check, 5);
        Check("the port stays open and quiet", check.Good == before && serial.IsOpen && port.Device.PortOpen);
        sender.Paused = false;
        Receive(serial, check, 2);
        Check(check.ToString(), check is { Damaged: 0, Missing: 0 } && check.Good > before + 20);
    }

    private static void ReaderPause(VirtualPort port, string name, int interval, int seconds)
    {
        Title($"the program does not read for {seconds} s, a frame every {interval} ms");
        int first = port.Device.Replaced;
        using var sender = new Sender(port.Device, interval);
        using var serial = OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 2);
        int replaced = port.Device.Replaced, resent = port.Device.Resent, pausedAt = sender.Count;
        Thread.Sleep(seconds * 1000);
        int old = serial.BytesToRead;
        double? oldest = null;
        check.Received = number => oldest ??= sender.Age(number, pausedAt - 5);
        Receive(serial, check, 2);
        Log($"{old} bytes were waiting, replaced {port.Device.Replaced - replaced}, resent {port.Device.Resent - resent}, the first frame after the pause was {oldest / 1000:0.0} s old");
        // The old frames are read by now, so these are new ones.
        int before = check.Good;
        check.Received = null;
        Receive(serial, check, 1);
        Check(check.ToString(), check is { Damaged: 0, Repeated: 0 } && check.Missing <= port.Device.Replaced - first && check.Good > before + 500 / interval);
    }

    private static void Unplug(VirtualPort port, string name)
    {
        Title("disconnect while the program reads");
        using var sender = new Sender(port.Device, 50);
        var lost = Lose(name, port.Unplug, "disconnect");
        Release(ref lost);
        WaitUntilGone(name, "after the disconnect");
    }

    private static void Held(VirtualPort port, string name)
    {
        Title("connect again while a program still holds the lost port");
        using var sender = new Sender(port.Device, 50);
        var lost = Lose(name, port.Unplug, "disconnect");
        Thread.Sleep(1000);
        Log($"after 1 s Windows still lists: {string.Join(' ', SerialPort.GetPortNames())}");
        port.Plug();
        Thread.Sleep(4000);
        Log($"4 s after connecting again Windows lists: {string.Join(' ', SerialPort.GetPortNames())}; opening {name}: {Try(name)}");
        Release(ref lost);
        Thread.Sleep(2000);
        Log($"2 s after the program closed the lost port: {string.Join(' ', SerialPort.GetPortNames())}; opening {name}: {Try(name)}");
        port.Unplug();
        WaitUntilGone(name, "after the disconnect");
        sender.Dispose();
        if (Connect(port, name) == name) Steady(port, name, 100, 2);
    }

    private static string Try(string name)
    {
        try
        {
            using var serial = OpenPort(name);
            var check = new FrameCheck();
            Receive(serial, check, 1);
            return check.ToString();
        }
        catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; }
    }

    /// <summary>Closes a lost port. SerialPort.Dispose leaves the handle open when the device is gone, and with it the COM name.</summary>
    private static void Release(ref SerialPort serial)
    {
        try { serial.Dispose(); } catch (Exception e) { Log($"closing the lost port: {e.GetType().Name}"); }
        serial = null;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static void ServerLost(VirtualPort port, string name)
    {
        Title("the connection breaks without a disconnect");
        SerialPort lost;
        using (new Sender(port.Device, 50)) lost = Lose(name, port.Server.Break, "break");
        Release(ref lost);
        WaitUntilGone(name, "after the break");
        int attempts = 0;
        for (var time = Stopwatch.StartNew(); attempts == 0 && time.Elapsed.TotalSeconds < 5; Thread.Sleep(20)) attempts = port.StopAttempts();
        Check($"the driver wanted to connect again ({attempts})", attempts > 0);
        // The server still listens, and the driver would come back after 30 s.
        bool back = false;
        for (var time = Stopwatch.StartNew(); !back && time.Elapsed.TotalSeconds < 35; Thread.Sleep(50)) back = port.Server.Connected;
        Check("it was stopped", !back);
    }

    private static void Crash(string name)
    {
        Title("the process is killed");
        var child = Start();
        try
        {
            for (var time = Stopwatch.StartNew(); BuiltInPort.CurrentName == null && time.Elapsed.TotalSeconds < 30;) Thread.Sleep(50);
            Thread.Sleep(2500); // another program tries the new port first
            var lost = Lose(name, () => { child.Kill(); child.WaitForExit(); }, "kill");
            Release(ref lost);
        }
        finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(); } }
        WaitUntilGone(name, "after the kill");

        // Listens in place of the dead process to see whether the driver comes back by itself.
        var listener = new TcpListener(IPAddress.Loopback, UsbipServer.DefaultPort) { ExclusiveAddressUse = true };
        listener.Start();
        var wait = Stopwatch.StartNew();
        while (!listener.Pending() && wait.Elapsed.TotalSeconds < 45) Thread.Sleep(100);
        Log(listener.Pending() ? $"the driver connected again by itself after {wait.Elapsed.TotalSeconds:0} s" : "the driver did not connect again within 45 s");
        listener.Stop();

        Title("start again after the crash");
        using var port = new VirtualPort(Log);
        if (Connect(port, name) == name) Steady(port, name, 100, 3);
    }

    private sealed class HeldController : IController
    {
        private static readonly Calibration Measured = Calibration.MeasuredHid("simulated");
        private long pattern = (long)Measured.Samples["P1"];
        public string Identity => "simulated";
        public void Move(string position) => Interlocked.Exchange(ref pattern, (long)Measured.Samples[position]);
        public Snapshot Read() { Thread.Sleep(8); return Snapshot.FromHid(BitConverter.GetBytes(Interlocked.Read(ref pattern))); }
        public void Dispose() { }
    }

    /// <summary>The worker of MetroBridge with a simulated controller, and this tool in place of the game.</summary>
    private static string Program(string expected)
    {
        Title("MetroBridge sends from a simulated controller");
        if (expected != null) WaitUntilGone(expected, "before the start");
        const string Brake = "PowerNotch=0,BrakeNotch=9";
        var controller = new HeldController();
        var profile = new Profile();
        var settings = new Settings { Port = BuiltInPort.Setting, SendOnDisconnect = true, Profiles = [profile], ProfileName = profile.Name };
        using var host = new BridgeHost(settings, () => [controller]);
        host.RefreshDevices();
        host.Start();
        Check("the port is there before connecting", Until(() => host.Status.View.PortName != null, 30));
        string name = host.Status.View.PortName;
        if (name == null) { Log(host.Status.View.PortError ?? "no name"); return null; }
        Check($"the name is {name}", (expected ?? name) == name);
        Thread.Sleep(3000); // another program tries the new port first
        Check("no game yet", host.Status.View.PortState == GamePortState.Waiting);
        var text = new StringBuilder();
        using (var game = OpenPort(name))
        {
            Check("opened by the game", Until(() => host.Status.View.PortState == GamePortState.Open, 2));
            host.Connect();
            Check("P1 arrives", Arrives(game, text, "PowerNotch=1,BrakeNotch=0", 3));
            controller.Move("P2");
            Check("P2 arrives", Arrives(game, text, "PowerNotch=2,BrakeNotch=0", 3));
            host.Disconnect();
            Check("the disconnect notch arrives", Arrives(game, text, Brake, 3) && Until(() => !host.Status.Busy, 2));
            Arrives(game, text, null, 1);
            Check("the port stays open and quiet", text.Length == 0 && game.IsOpen && host.Status.View.PortState == GamePortState.Open);
        }
        Check("closed by the game", Until(() => host.Status.View.PortState == GamePortState.Waiting, 2));
        host.Change(x => x.Target = GameTarget.Jrets);
        WaitUntilGone(name, "while JRETS is selected");
        host.Change(x => x.Target = GameTarget.Hmmsim);
        Check("the port comes back under the same name", Until(() => host.Status.View.PortName == name, 30));
        Thread.Sleep(3000);
        controller.Move("P1");
        var lost = OpenPort(name);
        host.Connect();
        Check("P1 arrives again", Arrives(lost, text, "PowerNotch=1,BrakeNotch=0", 3));
        var exit = Task.Run(host.Dispose);
        try { while (true) try { text.Append(ReadSome(lost)); } catch (TimeoutException) { } }
        catch (Exception e) { Log($"the game sees: {e.GetType().Name}"); }
        exit.Wait();
        string[] frames = text.ToString().Split(';', StringSplitOptions.RemoveEmptyEntries);
        string last = frames.LastOrDefault();
        Release(ref lost);
        Check($"the last frame before the program ended was {last}", last == Brake);
        return name;
    }

    private static bool Until(Func<bool> condition, int seconds)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds; Thread.Sleep(20)) if (condition()) return true;
        return condition();
    }

    /// <summary>Reads until the frame was there, or for the whole time without one. What was read until then is forgotten.</summary>
    private static bool Arrives(SerialPort port, StringBuilder text, string frame, int seconds)
    {
        text.Clear();
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds;)
        {
            try { text.Append(ReadSome(port)); } catch (TimeoutException) { continue; }
            if (frame == null || !text.ToString().Contains(frame + ";")) continue;
            text.Clear();
            return true;
        }
        return false;
    }

    private static Process Start() =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath, "port serve --interval 50 --seconds 30") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });

    /// <summary>Reads until the port fails and reports how the program notices.</summary>
    private static SerialPort Lose(string name, Action action, string verb)
    {
        var serial = OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 1);
        // Another thread, so that it happens while the program waits in a read.
        long start = Stopwatch.GetTimestamp();
        var cut = Task.Run(() => { Thread.Sleep(120); start = Stopwatch.GetTimestamp(); action(); });
        string failure = null;
        for (var time = Stopwatch.StartNew(); failure == null && time.Elapsed.TotalSeconds < 10;)
        {
            try { check.Add(ReadSome(serial)); }
            catch (TimeoutException) { }
            catch (Exception e) { failure = $"{e.GetType().Name}: {e.Message}"; }
        }
        long end = Stopwatch.GetTimestamp();
        cut.Wait();
        Log($"{Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:0} ms after the {verb} the program sees: {failure ?? "only time-outs"}");
        Check(check.ToString(), check.Damaged == 0 && check.Good > 0 && failure != null);
        return serial;
    }

    private static void WaitUntilGone(string name, string when)
    {
        var time = Stopwatch.StartNew();
        while (SerialPort.GetPortNames().Contains(name) && time.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
        Check($"{name} is gone {when} ({time.ElapsedMilliseconds} ms)", !SerialPort.GetPortNames().Contains(name));
    }

    private static void Receive(SerialPort serial, FrameCheck check, double seconds)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds;)
        {
            try { check.Add(ReadSome(serial)); }
            catch (TimeoutException) { }
        }
    }

    private static void Title(string text) { Log(""); Log($"== {text}"); }

    private static void Check(string name, bool result)
    {
        passed &= result;
        Log($"{(result ? "ok  " : "FAIL")} {name}");
    }

    private sealed class Sender : IDisposable
    {
        private readonly ManualResetEventSlim stop = new();
        private readonly Thread thread;

        private readonly List<long> times = [];

        public Sender(SerialDevice device, int interval)
        {
            thread = new Thread(() =>
            {
                var time = Stopwatch.StartNew();
                for (long next = 0; !stop.Wait((int)Math.Max(0, next - time.ElapsedMilliseconds)); next += interval)
                {
                    if (Paused) continue;
                    int number;
                    lock (times) { number = times.Count; times.Add(Stopwatch.GetTimestamp()); }
                    device.Offer(NumberedFrames.Numbered(number % NumberedFrames.Count));
                    if (interval == 0) Thread.Yield();
                }
            }) { IsBackground = true };
            thread.Start();
        }

        public volatile bool Paused;
        public int Count { get { lock (times) return times.Count; } }

        /// <summary>Milliseconds since this frame was sent: the newest one with the number, or the first one from the given position on.</summary>
        public double Age(int number, int from = -1)
        {
            lock (times)
            {
                int at = from < 0 ? times.Count - 1 - (times.Count - 1 - number % NumberedFrames.Count + NumberedFrames.Count) % NumberedFrames.Count : from + (number - from % NumberedFrames.Count + NumberedFrames.Count) % NumberedFrames.Count;
                return Stopwatch.GetElapsedTime(times[at]).TotalMilliseconds;
            }
        }

        public void Dispose() { stop.Set(); thread.Join(); }
    }
}
