using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MetroBridge;

/// <summary>
/// The COM port that MetroBridge offers: a USB serial adapter in software, plugged into the virtual USB controller of
/// usbip-win2. Windows creates the COM port for it, so no driver of our own is needed.
/// </summary>
internal sealed class VirtualPort : IGamePort
{
    private const string LineSettings = "115200 8N1";
    private const int NameMs = 500, CreateMs = 30_000, FlushMs = 200;
    // A program reads as soon as it opens the port, so this is only reached after sleep.
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(3);
    private readonly UsbipController controller;
    private readonly int tcpPort;
    private readonly Stopwatch nameless = Stopwatch.StartNew();
    private long nextName, written = long.MinValue;
    private bool plugged, disposed;

    /// <summary>Reserves the server and removes what a crash left behind. Nothing is plugged in yet.</summary>
    public VirtualPort(Action<string> log = null, int tcpPort = UsbipServer.DefaultPort)
    {
        if (!BuiltInPort.Available) throw new InvalidOperationException(Strings.Current.Get("error.port.unavailable"));
        this.tcpPort = tcpPort;
        controller = UsbipController.Open();
        log ??= text => { };
        Device = new SerialDevice(CdcDescriptors.Serial, log);
        try
        {
            // The driver refuses this when it is another version than the one these structures were written for.
            controller.Devices();
            // Fails while another copy runs, before its connection is touched.
            try { Server = new UsbipServer(Device, tcpPort, log); }
            catch (SocketException e) { throw new IOException(Strings.Current.Get("error.port.busy"), e); }
            // What a crashed run left behind would otherwise connect to the new server by itself.
            bool left = controller.Detach(tcpPort);
            int attempts = controller.StopAttempts(tcpPort);
            if (left || attempts > 0) log($"left by an earlier run: connected {left}, attempts {attempts}");
            Server.Start();
        }
        catch { Server?.Dispose(); controller.Dispose(); throw; }
    }

    public static VirtualPort Create()
    {
        try
        {
            var port = new VirtualPort();
            try { port.Plug(); return port; }
            catch { port.Dispose(); throw; }
        }
        catch (Exception e) when (e is Win32Exception or InvalidDataException)
        {
            throw new IOException(Strings.Current.Format("error.port.driver", ("reason", e.Message)), e);
        }
    }

    public SerialDevice Device { get; }
    public UsbipServer Server { get; }
    public string Name { get; private set; }

    // Other programs try every new port with other settings, which must not look like the game.
    public GamePortState State => !Device.PortOpen || Device.LineCoding != LineSettings ? GamePortState.Waiting
        : Device.WithoutRead > StallLimit ? GamePortState.Stalled : GamePortState.Open;

    /// <summary>Returns the port of the virtual hub.</summary>
    public int Plug()
    {
        nameless.Restart();
        int port = controller.Attach(tcpPort);
        plugged = true;
        return port;
    }

    public void Unplug()
    {
        plugged = false;
        Name = null;
        controller.Detach(tcpPort);
    }

    public int StopAttempts() => controller.StopAttempts(tcpPort);

    public void Check()
    {
        if (!plugged || !Server.Connected) throw new IOException(Strings.Current.Get("error.port.lost"));
        // The user can give the port another number while it is plugged in.
        if (Environment.TickCount64 >= nextName)
        {
            nextName = Environment.TickCount64 + (Name == null ? NameMs / 10 : NameMs);
            Name = UsbipController.PortName(CdcDescriptors.Serial);
        }
        if (Name != null) nameless.Restart();
        else if (nameless.ElapsedMilliseconds > CreateMs) throw new IOException(Strings.Current.Get("error.port.missing"));
    }

    public void Write(string frame)
    {
        Device.Offer(Encoding.ASCII.GetBytes(Protocol.Validate(frame)));
        written = Environment.TickCount64;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // The game needs a moment to read the last frame, such as the brake that is sent on disconnect.
        if (Device.PortOpen && written > Environment.TickCount64 - FlushMs) Thread.Sleep(FlushMs);
        // The driver has to unplug first. If the server went first, the driver would try to connect again.
        try { Unplug(); StopAttempts(); }
        finally { Server.Dispose(); controller.Dispose(); }
    }
}
