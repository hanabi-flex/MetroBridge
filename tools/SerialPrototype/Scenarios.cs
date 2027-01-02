using System.Diagnostics;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;

namespace SerialPrototype;

/// <summary>Runs the cases from docs/DRIVERS.md with the real driver and reports what a program at the COM port sees.</summary>
internal static class Scenarios
{
    private static bool passed = true;

    /// <summary>
    /// Runs the named cases, or all of them. There is only one virtual device, so two runs at the same time would disturb
    /// each other.
    /// </summary>
    public static bool Run(string[] cases)
    {
        Program.Log($"administrator: {Program.Elevated}");
        string name = null;
        foreach (string item in cases.Length > 0 ? cases : ["read", "cancel", "pause", "unplug", "held", "break", "crash"])
        {
            using var port = new VirtualPort(Program.Log);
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
        using (var controller = HostController.Open())
            Check("nothing is left in the driver", controller.Devices().All(x => x.Service != UsbipServer.DefaultPort.ToString()) && controller.StopAttempts(UsbipServer.DefaultPort) == 0);
        Program.Log(passed ? "All cases passed." : "Some cases FAILED.");
        return passed;
    }

    private static string Connect(VirtualPort port, string expected)
    {
        Title("connect");
        // Windows lists a port for a moment after it is gone, and that must not count as the new one.
        if (expected != null) WaitUntilGone(expected, "before connecting");
        var time = Stopwatch.StartNew();
        port.Connect();
        string name = port.WaitForName(TimeSpan.FromSeconds(60));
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
        Program.Log($"other programs opened the port {tries} times in the first {time.ElapsedMilliseconds - 500} ms");
    }

    private static void Steady(VirtualPort port, string name, int interval, int seconds)
    {
        Title($"a frame every {interval} ms for {seconds} s");
        int replaced = port.Device.Replaced;
        using var sender = new Sender(port.Device, interval);
        using var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        var delays = new List<double>();
        check.Received = number => delays.Add(sender.Age(number));
        Receive(serial, check, seconds);
        delays.Sort();
        if (delays.Count > 0) Program.Log($"delay: median {delays[delays.Count / 2]:0.00} ms, 99% {delays[delays.Count * 99 / 100]:0.00} ms, longest {delays[^1]:0.00} ms");
        Program.Log($"line settings at the device: {port.Device.LineCoding}, DSR {serial.DsrHolding}, DCD {serial.CDHolding}");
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
        using var serial = Program.OpenPort(name);
        using (new Sender(port.Device, 0))
        {
            for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds; rounds++)
            {
                for (var filling = Stopwatch.StartNew(); serial.BytesToRead < 12000 && filling.ElapsedMilliseconds < 500;) Thread.Sleep(1);
                while (serial.BytesToRead > 4000) check.Add(Program.ReadSome(serial));
            }
        }
        Receive(serial, check, 1);
        sent = port.Device.Sent - sent;
        resent = port.Device.Resent - resent;
        Program.Log($"{rounds} rounds, sent {sent}, of these {resent} again after a cancelled read");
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
        int first = port.Device.Replaced;
        using var sender = new Sender(port.Device, interval);
        using var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 2);
        int replaced = port.Device.Replaced, resent = port.Device.Resent, pausedAt = sender.Count;
        Thread.Sleep(seconds * 1000);
        int old = serial.BytesToRead;
        double? oldest = null;
        check.Received = number => oldest ??= sender.Age(number, pausedAt - 5);
        Receive(serial, check, 2);
        Program.Log($"{old} bytes were waiting, replaced {port.Device.Replaced - replaced}, resent {port.Device.Resent - resent}, the first frame after the pause was {oldest / 1000:0.0} s old");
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
        var lost = Lose(name, port.Disconnect, "disconnect");
        Release(ref lost);
        WaitUntilGone(name, "after the disconnect");
    }

    private static void Held(VirtualPort port, string name)
    {
        Title("connect again while a program still holds the lost port");
        using var sender = new Sender(port.Device, 50);
        var lost = Lose(name, port.Disconnect, "disconnect");
        Thread.Sleep(1000);
        Program.Log($"after 1 s Windows still lists: {string.Join(' ', SerialPort.GetPortNames())}");
        port.Connect();
        Thread.Sleep(4000);
        Program.Log($"4 s after connecting again Windows lists: {string.Join(' ', SerialPort.GetPortNames())}; opening {name}: {Try(name)}");
        Release(ref lost);
        Thread.Sleep(2000);
        Program.Log($"2 s after the program closed the lost port: {string.Join(' ', SerialPort.GetPortNames())}; opening {name}: {Try(name)}");
        port.Disconnect();
        WaitUntilGone(name, "after the disconnect");
        sender.Dispose();
        if (Connect(port, name) == name) Steady(port, name, 100, 2);
    }

    private static string Try(string name)
    {
        try
        {
            using var serial = Program.OpenPort(name);
            var check = new FrameCheck();
            Receive(serial, check, 1);
            return check.ToString();
        }
        catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; }
    }

    /// <summary>Closes a lost port. SerialPort.Dispose leaves the handle open when the device is gone, and with it the COM name.</summary>
    private static void Release(ref SerialPort serial)
    {
        try { serial.Dispose(); } catch (Exception e) { Program.Log($"closing the lost port: {e.GetType().Name}"); }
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
            for (var time = Stopwatch.StartNew(); HostController.PortName(Program.Serial) == null && time.Elapsed.TotalSeconds < 30;) Thread.Sleep(50);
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
        Program.Log(listener.Pending() ? $"the driver connected again by itself after {wait.Elapsed.TotalSeconds:0} s" : "the driver did not connect again within 45 s");
        listener.Stop();

        Title("start again after the crash");
        using var port = new VirtualPort(Program.Log);
        if (Connect(port, name) == name) Steady(port, name, 100, 3);
    }

    private static Process Start() =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath, "serve --interval 50 --seconds 30") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });

    /// <summary>Reads until the port fails and reports how the program notices.</summary>
    private static SerialPort Lose(string name, Action action, string verb)
    {
        var serial = Program.OpenPort(name);
        var check = new FrameCheck();
        Receive(serial, check, 1);
        // Another thread, so that it happens while the program waits in a read.
        long start = Stopwatch.GetTimestamp();
        var cut = Task.Run(() => { Thread.Sleep(120); start = Stopwatch.GetTimestamp(); action(); });
        string failure = null;
        for (var time = Stopwatch.StartNew(); failure == null && time.Elapsed.TotalSeconds < 10;)
        {
            try { check.Add(Program.ReadSome(serial)); }
            catch (TimeoutException) { }
            catch (Exception e) { failure = $"{e.GetType().Name}: {e.Message}"; }
        }
        long end = Stopwatch.GetTimestamp();
        cut.Wait();
        Program.Log($"{Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:0} ms after the {verb} the program sees: {failure ?? "only time-outs"}");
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
            try { check.Add(Program.ReadSome(serial)); }
            catch (TimeoutException) { }
        }
    }

    private static void Title(string text) { Program.Log(""); Program.Log($"== {text}"); }

    private static void Check(string name, bool result)
    {
        passed &= result;
        Program.Log($"{(result ? "ok  " : "FAIL")} {name}");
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
                    device.Offer(Frames.Numbered(number % Frames.Count));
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
                int at = from < 0 ? times.Count - 1 - (times.Count - 1 - number % Frames.Count + Frames.Count) % Frames.Count : from + (number - from % Frames.Count + Frames.Count) % Frames.Count;
                return Stopwatch.GetElapsedTime(times[at]).TotalMilliseconds;
            }
        }

        public void Dispose() { stop.Set(); thread.Join(); }
    }
}
