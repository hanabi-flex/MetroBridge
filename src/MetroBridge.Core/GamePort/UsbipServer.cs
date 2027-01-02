using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MetroBridge;

/// <summary>Offers one <see cref="SerialDevice"/> over USB/IP 1.1.1 on the loopback address only.</summary>
internal sealed class UsbipServer : IDisposable
{
    // The port stays the same, so that a new start finds the attempts that the driver still makes for a crashed one.
    // 18509-18524 and 28509-28524 are used by HIDMaestro.
    public const int DefaultPort = 18540;
    public const string BusId = "1-1";
    private const ushort Version = 0x0111;
    private const uint Busy = 2, UnknownDevice = 4;
    private readonly object sync = new();
    private readonly Socket listener = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
    private readonly SerialDevice device;
    private readonly Action<string> log;
    private Socket connection;
    private volatile bool stopping;

    /// <summary>Reserves the port, which fails while another copy runs. Nobody can connect before <see cref="Start"/>.</summary>
    public UsbipServer(SerialDevice device, int port, Action<string> log)
    {
        this.device = device;
        this.log = log;
        try { listener.Bind(new IPEndPoint(IPAddress.Loopback, port)); } catch { listener.Dispose(); throw; }
        Port = ((IPEndPoint)listener.LocalEndPoint).Port;
    }

    public int Port { get; }
    public bool Connected { get { lock (sync) return connection != null; } }

    public void Start()
    {
        listener.Listen();
        new Thread(Accept) { IsBackground = true, Name = "USB/IP server" }.Start();
    }

    public void Dispose()
    {
        stopping = true;
        listener.Dispose();
        Break();
    }

    /// <summary>Closes the connection without telling the driver, as a crash does.</summary>
    public void Break() { lock (sync) connection?.Dispose(); }

    private void Accept()
    {
        while (!stopping)
        {
            Socket client;
            try { client = listener.Accept(); }
            catch (Exception e) when (stopping || e is SocketException) { continue; }
            // A client that stays silent must not keep the driver waiting: until it gets an answer, no program can plug in or unplug.
            new Thread(() => Handle(client)) { IsBackground = true, Name = "USB/IP connection" }.Start();
        }
    }

    private void Handle(Socket client)
    {
        try
        {
            client.NoDelay = true;
            client.SendTimeout = client.ReceiveTimeout = 2000;
            Serve(client);
        }
        catch (Exception e) when (stopping || e is IOException or SocketException or ObjectDisposedException or InvalidDataException)
        {
            if (!stopping) log($"connection ended: {e.Message}");
        }
        finally
        {
            lock (sync)
            {
                if (connection == client) { device.Detach(); connection = null; }
            }
            client.Dispose();
        }
    }

    /// <summary>After a disconnect the driver may be back before the end of the old connection was noticed.</summary>
    private bool Claim(Socket client)
    {
        for (int attempt = 0; ; attempt++)
        {
            lock (sync) if (connection == null) { connection = client; return true; }
            if (attempt == 100) return false;
            Thread.Sleep(10);
        }
    }

    private void Serve(Socket client)
    {
        using var stream = new NetworkStream(client, false);
        byte[] request = Read(stream, 8);
        if (BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(2)) != 0x8003) throw new InvalidDataException("only the import request is supported");
        string busId = Encoding.ASCII.GetString(Read(stream, 32)).TrimEnd('\0');
        uint status = busId != BusId ? UnknownDevice : Claim(client) ? 0 : Busy;
        if (status != 0) { stream.Write(ImportReply(status)); return; }
        client.ReceiveTimeout = 0;
        // The device calls this under its lock, so replies never mix. Requests only follow the import reply.
        device.Attach(message =>
        {
            try { stream.Write(message); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { client.Dispose(); }
        });
        stream.Write(ImportReply(0));
        log("the driver connected");
        while (true)
        {
            byte[] header = Read(stream, 48);
            uint command = UInt(header, 0), sequence = UInt(header, 4);
            if (command == 2) { device.OnUnlink(sequence, UInt(header, 20)); continue; }
            if (command != 1) throw new InvalidDataException($"unknown command {command}");
            bool input = UInt(header, 12) == 1;
            int length = (int)UInt(header, 24);
            if (length is < 0 or > 1 << 20) throw new InvalidDataException($"transfer of {length} bytes");
            byte[] data = input || length == 0 ? [] : Read(stream, length);
            device.OnSubmit(new Submit(sequence, input, UInt(header, 16), length, header[40..48], data));
        }
    }

    private static byte[] ImportReply(uint status)
    {
        var reply = new byte[status == 0 ? 8 + 312 : 8];
        BinaryPrimitives.WriteUInt16BigEndian(reply, Version);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2), 3);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4), status);
        if (status != 0) return reply;
        var body = reply.AsSpan(8);
        Encoding.ASCII.GetBytes("/metrobridge/" + BusId, body);
        Encoding.ASCII.GetBytes(BusId, body[256..]);
        BinaryPrimitives.WriteUInt32BigEndian(body[288..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(body[292..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(body[296..], 2); // full speed
        BinaryPrimitives.WriteUInt16BigEndian(body[300..], CdcDescriptors.VendorId);
        BinaryPrimitives.WriteUInt16BigEndian(body[302..], CdcDescriptors.ProductId);
        BinaryPrimitives.WriteUInt16BigEndian(body[304..], CdcDescriptors.Revision);
        new byte[] { 0xEF, 0x02, 0x01, 1, 1, 2 }.CopyTo(body[306..]);
        return reply;
    }

    private static uint UInt(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));

    private static byte[] Read(Stream stream, int length)
    {
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }
}
