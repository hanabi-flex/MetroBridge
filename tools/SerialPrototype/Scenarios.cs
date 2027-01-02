using System.Diagnostics;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;

namespace SerialPrototype;

/// <summary>Runs the cases from docs/DRIVERS.md with the real driver and reports what a program at the COM port sees.</summary>
internal static class Scenarios
{
    private static bool passed = true;

    public static bool Run()
    {
        Program.Log($"administrator: {Program.Elevated}");
        string name;
        using (var port = new VirtualPort(Program.Log))
        {
            name = Connect(port);
            if (name == null) return false;
            Steady(port, name, 100, 20);
            Steady(port, name, 5, 10);
            Reopen(port, name);
            SenderPause(port, name);
            ReaderPause(port, name, 100, 20);
            ReaderPause(port, name, 5, 20);
            Unplug(port, name);
            Check("the same COM number after connecting again", Connect(port) == name);
            Steady(port, name, 100, 5);
            ServerLost(port, name);
        }
        Crash(name);
        WaitUntilGone(name, "after the end");
        using (var controller = HostController.Open())
            Check("nothing is left in the driver", controller.Devices().All(x => x.Service != UsbipServer.DefaultPort.ToString()) && controller.StopAttempts(UsbipServer.DefaultPort) == 0);
        Program.Log(passed ? "All cases passed." : "Some cases FAILED.");
        return passed;
    }

    private static string Connect(VirtualPort port)
    {
        Title("connect");
        var time = Stopwatch.StartNew();
        port.Connect();
        string name = port.WaitForName(TimeSpan.FromSeconds(60));
        Check($"{name} after {time.ElapsedMilliseconds} ms", name != null);
        return name;
    }

    private static void Steady(VirtualPort port, string name, int interval, int seconds)
    {
        Title($"a frame every {interval} ms for {seconds} s");
        int replaced = port.Device.Replaced;
        using var sender = new Sender(port.Device, interval);
        using var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        var delays = new List<double>();
        check.Received = number => delays.Add(Stopwatch.GetElapsedTime(sender.Times[number]).TotalMilliseconds);
        Receive(serial, check, seconds);
        delays.Sort();
        if (delays.Count > 0) Program.Log($"delay: median {delays[delays.Count / 2]:0.00} ms, 99% {delays[delays.Count * 99 / 100]:0.00} ms, longest {delays[^1]:0.00} ms");
        Program.Log($"line settings at the device: {port.Device.LineCoding}, DSR {serial.DsrHolding}, DCD {serial.CDHolding}");
        Check(check.ToString(), check is { Damaged: 0, Repeated: 0 } && check.Missing <= port.Device.Replaced - replaced && check.Good > seconds * 1000 / interval / 2 && port.Device.LineCoding == "115200 8N1");
    }

    private static void Reopen(VirtualPort port, string name)
    {
        Title("close and open ten times while sending");
        using var sender = new Sender(port.Device, 20);
        int damaged = 0, empty = 0;
        for (int i = 0; i < 10; i++)
        {
            var check = new FrameCheck();
            using (var serial = Program.OpenPort(name)) Receive(serial, check, 0.5);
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
        using var serial = Program.OpenPort(name);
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
        using var sender = new Sender(port.Device, interval);
        using var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 2);
        int replaced = port.Device.Replaced, resent = port.Device.Resent;
        Thread.Sleep(seconds * 1000);
        int old = serial.BytesToRead;
        double oldest = 0;
        check.Received = number => oldest = Math.Max(oldest, Stopwatch.GetElapsedTime(sender.Times[number]).TotalMilliseconds);
        var time = Stopwatch.StartNew();
        Receive(serial, check, 3);
        Program.Log($"{old} bytes were waiting, replaced {port.Device.Replaced - replaced}, resent {port.Device.Resent - resent}, oldest frame {oldest / 1000:0.0} s (numbers repeat every {Frames.Count * interval / 1000.0:0.0} s)");
        Check(check.ToString(), check.Damaged == 0 && check.Good > 0);
    }

    private static void Unplug(VirtualPort port, string name)
    {
        Title("disconnect while the program reads");
        using var sender = new Sender(port.Device, 50);
        Lose(name, port.Disconnect, "disconnect");
        WaitUntilGone(name, "after the disconnect");
    }

    private static void ServerLost(VirtualPort port, string name)
    {
        Title("the connection breaks without a disconnect");
        using (new Sender(port.Device, 50)) Lose(name, port.Server.Break, "break");
        WaitUntilGone(name, "after the break");
        int attempts = port.StopAttempts();
        Check($"the driver wanted to connect again ({attempts}) and was stopped", port.StopAttempts() == 0);
    }

    private static void Crash(string name)
    {
        Title("the process is killed");
        using (var child = Start())
        {
            for (var time = Stopwatch.StartNew(); HostController.PortName(Program.Serial) == null && time.Elapsed.TotalSeconds < 30;) Thread.Sleep(50);
            Thread.Sleep(500);
            Lose(name, () => { child.Kill(); child.WaitForExit(); }, "kill");
        }
        WaitUntilGone(name, "after the kill");

        // Listens in place of the dead process to see whether the driver comes back by itself.
        var listener = new TcpListener(IPAddress.Loopback, UsbipServer.DefaultPort) { ExclusiveAddressUse = true };
        listener.Start();
        var wait = Stopwatch.StartNew();
        while (!listener.Pending() && wait.Elapsed.TotalSeconds < 45) Thread.Sleep(100);
        Program.Log(listener.Pending() ? $"the driver connected again by itself after {wait.Elapsed.TotalSeconds:0} s" : "the driver did not connect again within 45 s");
        listener.Stop();

        Title("start again after the crash");
        using var port = new VirtualPort(Program.Log);
        if (Connect(port) == name) Steady(port, name, 100, 5); else Check("the same COM number after the crash", false);
    }

    private static Process Start() =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath, "serve --interval 50") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });

    /// <summary>Reads until the port fails and reports how the program notices.</summary>
    private static void Lose(string name, Action action, string verb)
    {
        var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 1);
        action();
        var time = Stopwatch.StartNew();
        string failure = null;
        while (failure == null && time.Elapsed.TotalSeconds < 10)
        {
            try { check.Add(Program.ReadSome(serial)); }
            catch (TimeoutException) { }
            catch (Exception e) { failure = $"{e.GetType().Name}: {e.Message}"; }
        }
        Program.Log($"{time.ElapsedMilliseconds} ms after the {verb} the program sees: {failure ?? "only time-outs"}");
        Check(check.ToString(), check is { Damaged: 0 } && check.Good > 0);
        try { serial.Dispose(); } catch (Exception e) { Program.Log($"closing the lost port: {e.GetType().Name}"); }
    }

    private static void WaitUntilGone(string name, string when)
    {
        var time = Stopwatch.StartNew();
        while (SerialPort.GetPortNames().Contains(name) && time.Elapsed.TotalSeconds < 30) Thread.Sleep(20);
        Check($"{name} is gone {when} ({time.ElapsedMilliseconds} ms)", !SerialPort.GetPortNames().Contains(name));
    }

    private static void Receive(SerialPort serial, FrameCheck check, double seconds)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds;)
        {
            try { check.Add(Program.ReadSome(serial)); }
            catch (TimeoutException) { }
        }
    }

    private static void Title(string text) { Console.WriteLine(); Program.Log($"== {text}"); }

    private static void Check(string name, bool result)
    {
        passed &= result;
        Program.Log($"{(result ? "ok  " : "FAIL")} {name}");
    }

    private sealed class Sender : IDisposable
    {
        private readonly ManualResetEventSlim stop = new();
        private readonly Thread thread;

        public Sender(SerialDevice device, int interval)
        {
            thread = new Thread(() =>
            {
                var time = Stopwatch.StartNew();
                long next = 0;
                for (int number = 0; !stop.Wait((int)Math.Max(0, next - time.ElapsedMilliseconds)); next += interval)
                {
                    if (Paused) continue;
                    Times[number] = Stopwatch.GetTimestamp();
                    device.Offer(Frames.Numbered(number));
                    number = (number + 1) % Frames.Count;
                }
            }) { IsBackground = true };
            thread.Start();
        }

        public long[] Times { get; } = new long[Frames.Count];
        public volatile bool Paused;

        public void Dispose() { stop.Set(); thread.Join(); }
    }
}
