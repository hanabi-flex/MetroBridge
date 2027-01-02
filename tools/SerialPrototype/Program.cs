using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Ports;
using System.Security.Principal;
using System.Text;

namespace SerialPrototype;

internal static class Program
{
    public const string Serial = "MBPROTO0001";
    // A program reads as soon as it opens the port, so this is only reached after sleep.
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(3);
    private const string Stalled = "the port is open but is not read, as after sleep: choose another port in the game and then this one again";
    private const string OutOfRange = "the game lists only COM2 to COM11; give the port a free number from that range in Device Manager (port settings, advanced; needs administrator rights)";
    private static readonly BlockingCollection<string> lines = [];

    private static int Main(string[] arguments)
    {
        var writer = new Thread(() => { foreach (string line in lines.GetConsumingEnumerable()) Console.WriteLine(line); }) { IsBackground = true };
        writer.Start();
        int result = Run(arguments);
        lines.CompleteAdding();
        writer.Join(2000);
        return result;
    }

    private static int Run(string[] arguments)
    {
        try
        {
            switch (arguments.FirstOrDefault())
            {
                case "selftest": return SelfTest.Run() ? 0 : 1;
                case "info": Info(); return 0;
                case "serve": Serve(Option(arguments, "--interval", 100), Option(arguments, "--seconds", 0), arguments.Contains("--slow")); return 0;
                case "read" when arguments.Length > 1: Read(arguments[1], Option(arguments, "--seconds", 10)); return 0;
                case "test":
                    Console.CancelKeyPress += (_, _) => Clear();
                    return Scenarios.Run(arguments[1..]) ? 0 : 1;
                case "cleanup": Cleanup(); return 0;
                default:
                    Console.WriteLine("""
                        selftest                                    checks the USB/IP server without the driver
                        info                                        lists the connected virtual devices; changes nothing
                        serve [--interval ms] [--seconds s] [--slow] connects the COM port and sends frames (p pause, q quit)
                        read COMx [--seconds s]                     opens a port at 115200 8N1 and checks the frames
                        test [read pause unplug break crash]        connects the port, runs the named cases or all, and reports what a program sees
                        cleanup                                     removes what a crashed prototype left in the driver
                        """);
                    return 2;
            }
        }
        catch (Exception e)
        {
            Log($"failed: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }

    /// <summary>Does not wait for the console, which stops while somebody selects text in it. The driver would wait as well.</summary>
    public static void Log(string text) { if (!lines.IsAddingCompleted) lines.Add(text.Length == 0 ? "" : $"[{DateTime.Now:HH:mm:ss.fff}] {text}"); }

    public static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    private static int Option(string[] arguments, string name, int fallback)
    {
        int at = Array.IndexOf(arguments, name);
        return at < 0 ? fallback : int.Parse(arguments[at + 1]);
    }

    private static void Info()
    {
        using var controller = HostController.Open();
        Log($"administrator: {Elevated}");
        Log($"controller: {controller.Path}");
        var devices = controller.Devices();
        Log($"the driver accepted the request; {devices.Count} device(s) connected");
        foreach (var device in devices) Log($"  {device}");
        Log($"ports: {string.Join(' ', SerialPort.GetPortNames())}; prototype: {HostController.PortName(Serial) ?? "-"}");
    }

    private static void Cleanup()
    {
        // Fails while another copy runs, whose connection must stay.
        using var reserved = new UsbipServer(new SerialDevice(Serial, Log), UsbipServer.DefaultPort, Log);
        Clear();
    }

    private static void Clear()
    {
        using var controller = HostController.Open();
        Log($"disconnected: {controller.Detach(UsbipServer.DefaultPort)}, stopped attempts: {controller.StopAttempts(UsbipServer.DefaultPort)}");
    }

    private static void Serve(int interval, int seconds, bool slow)
    {
        using var port = new VirtualPort(Log);
        using var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
        port.Connect();
        string name = port.WaitForName(TimeSpan.FromSeconds(30));
        Log($"{name ?? "no COM port"} is ready");
        if (name != null && !GameLists(name)) Log($"{name}: {OutOfRange}");
        var started = Stopwatch.StartNew();
        var report = Stopwatch.StartNew();
        bool paused = false, stalled = false;
        var last = DateTime.UtcNow;
        for (int number = 0; !stop.Wait(interval) && (seconds == 0 || started.Elapsed.TotalSeconds < seconds);)
        {
            if (!Console.IsInputRedirected && Console.KeyAvailable)
            {
                char key = Console.ReadKey(true).KeyChar;
                if (key == 'q') break;
                if (key == 'p') { paused = !paused; Log(paused ? "paused" : "sending"); }
            }
            if (DateTime.UtcNow - last > TimeSpan.FromSeconds(2)) Log($"this process stood still for {(DateTime.UtcNow - last).TotalSeconds:0} s, as in sleep");
            last = DateTime.UtcNow;
            bool stalls = port.Device.WithoutRead > StallLimit;
            if (stalls != stalled) Log(stalls ? Stalled : "the port is read again or closed");
            stalled = stalls;
            if (!paused) port.Device.Offer(slow ? Frames.Slow(started.Elapsed) : Frames.Numbered(number++));
            if (report.Elapsed.TotalSeconds < 5) continue;
            report.Restart();
            Log(port.Summary);
        }
        Log(port.Summary);
    }

    private static void Read(string name, int seconds)
    {
        var check = new FrameCheck();
        using var port = OpenPort(name);
        Log($"{name} opened at 115200 8N1, DSR {port.DsrHolding}, DCD {port.CDHolding}");
        var last = DateTime.UtcNow;
        try
        {
            for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < seconds;)
            {
                try { check.Add(ReadSome(port)); }
                catch (TimeoutException) { continue; }
                if (DateTime.UtcNow - last > TimeSpan.FromSeconds(1)) Log($"data again after {(DateTime.UtcNow - last).TotalSeconds:0.0} s; {check}");
                last = DateTime.UtcNow;
            }
        }
        finally { Log(check.ToString()); }
    }

    public static bool GameLists(string name) => name.StartsWith("COM") && int.TryParse(name.AsSpan(3), out int number) && number is >= 2 and <= 11;

    public static SerialPort OpenPort(string name)
    {
        var port = new SerialPort(name, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 200, DtrEnable = true };
        port.Open();
        return port;
    }

    public static string ReadSome(SerialPort port)
    {
        var buffer = new byte[4096];
        return Encoding.ASCII.GetString(buffer, 0, port.Read(buffer, 0, buffer.Length));
    }
}

/// <summary>The server together with its connection to the driver.</summary>
internal sealed class VirtualPort : IDisposable
{
    private readonly HostController controller = HostController.Open();
    private readonly Action<string> log;
    private readonly int tcpPort;
    private bool disposed;

    public VirtualPort(Action<string> log, int tcpPort = UsbipServer.DefaultPort)
    {
        this.log = log;
        this.tcpPort = tcpPort;
        Device = new SerialDevice(Program.Serial, log);
        // Fails while another copy runs, before its connection is touched.
        Server = new UsbipServer(Device, tcpPort, log);
        // What a crashed run left behind would otherwise connect to the new server by itself.
        bool left = controller.Detach(tcpPort);
        int attempts = controller.StopAttempts(tcpPort);
        if (left || attempts > 0) log($"left by an earlier run: connected {left}, attempts {attempts}");
        Server.Start();
    }

    public SerialDevice Device { get; }
    public UsbipServer Server { get; }
    public string Summary => $"open {Device.PortOpen}, sent {Device.Sent}, replaced {Device.Replaced}, resent {Device.Resent}, not open {Device.Dropped}, received {Device.ReceivedBytes} bytes";

    public void Connect()
    {
        var time = Stopwatch.StartNew();
        int port = controller.Attach(tcpPort);
        log($"connected to hub port {port} after {time.ElapsedMilliseconds} ms");
    }

    public void Disconnect() { controller.Detach(tcpPort); }

    public int StopAttempts() => controller.StopAttempts(tcpPort);

    public string WaitForName(TimeSpan limit)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed < limit; Thread.Sleep(20))
            if (HostController.PortName(Program.Serial) is { } name) return name;
        return null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // The driver has to disconnect first. If the server went first, the driver would try to connect again.
        try { Disconnect(); StopAttempts(); } finally { Server.Dispose(); controller.Dispose(); }
    }
}
