using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SerialPrototype;

/// <summary>Offers one <see cref="SerialDevice"/> over USB/IP 1.1.1 on the loopback address only.</summary>
internal sealed class UsbipServer : IDisposable
{
    // The port stays the same, so that a new start finds the attempts that the driver still makes for a crashed one.
    // 18509-18524 and 28509-28524 are used by HIDMaestro.
    public const int DefaultPort = 18540;
    public const string BusId = "1-1";
    private const ushort Version = 0x0111;
    private readonly TcpListener listener;
    private readonly SerialDevice device;
    private readonly Action<string> log;
    private Socket connection;
    private volatile bool stopping;

    public UsbipServer(SerialDevice device, int port, Action<string> log)
    {
        this.device = device;
        this.log = log;
        listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(Accept) { IsBackground = true, Name = "USB/IP server" }.Start();
    }

    public int Port { get; }
    public bool Connected => connection != null;

    public void Dispose()
    {
        stopping = true;
        listener.Stop();
        connection?.Dispose();
    }

    /// <summary>Closes the connection without telling the driver, as a crash does.</summary>
    public void Break() { connection?.Dispose(); }

    private void Accept()
    {
        while (!stopping)
        {
            try
            {
                using var client = listener.AcceptSocket();
                client.NoDelay = true;
                client.SendTimeout = 2000;
                Serve(client);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or InvalidDataException)
            {
                if (!stopping) log($"connection ended: {e.Message}");
            }
            finally
            {
                if (connection != null) { connection = null; device.Detach(); }
            }
        }
    }

    private void Serve(Socket client)
    {
        using var stream = new NetworkStream(client, false);
        byte[] request = Read(stream, 8);
        if (BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(2)) != 0x8003) throw new InvalidDataException("only the import request is supported");
        string busId = Encoding.ASCII.GetString(Read(stream, 32)).TrimEnd('\0');
        bool known = busId == BusId;
        stream.Write(ImportReply(known));
        if (!known) return;
        connection = client;
        // The device calls this under its lock, so replies never mix.
        device.Attach(message =>
        {
            try { stream.Write(message); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { client.Dispose(); }
        });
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

    private static byte[] ImportReply(bool known)
    {
        var reply = new byte[known ? 8 + 312 : 8];
        BinaryPrimitives.WriteUInt16BigEndian(reply, Version);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2), 3);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4), known ? 0u : 4u);
        if (!known) return reply;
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
