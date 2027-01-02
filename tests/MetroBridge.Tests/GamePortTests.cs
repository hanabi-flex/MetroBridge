using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using MetroBridge;

/// <summary>The built-in port without the driver: these tests play the driver against the real server.</summary>
internal static class GamePortTests
{
    public static IEnumerable<KeyValuePair<string, Action>> All => new Dictionary<string, Action>
    {
        ["game port descriptors, port range and test frames"] = () => { Descriptors(); Format(); },
        ["game port server: USB requests, frames, cancelled reads and sleep"] = Server
    };

    private static void Server()
    {
        var device = new SerialDevice("TEST0001", _ => { });
        using var server = new UsbipServer(device, 0, _ => { });
        server.Start();
        using var silent = new TcpClient("127.0.0.1", server.Port);
        using (var client = new Client(server.Port, "9-9")) Check("an unknown device is refused", client.Status == 4);
        using (var client = new Client(server.Port, UsbipServer.BusId))
        {
            Traffic(client, device);
            using var second = new Client(server.Port, UsbipServer.BusId);
            Check("a second connection is refused as busy", second.Status == 2 && server.Connected);
        }
        for (int i = 0; i < 100 && server.Connected; i++) Thread.Sleep(20);
        Check("a lost connection closes the port", !server.Connected && !device.PortOpen);
        using (var client = new Client(server.Port, UsbipServer.BusId)) Check("the device can be connected again", client.Status == 0);
    }

    private static void Descriptors()
    {
        byte[] configuration = CdcDescriptors.Configuration();
        int at = 0, endpoints = 0;
        while (at < configuration.Length && configuration[at] > 0) { if (configuration[at + 1] == 5) endpoints++; at += configuration[at]; }
        Check("the descriptors are complete", at == configuration.Length && configuration[2] == at && endpoints == 3 && CdcDescriptors.Device().Length == 18);
    }

    private static void Format()
    {
        Check("the ports that the game lists", new[] { "COM1", "COM2", "COM11", "COM12", "LPT3" }.Select(BuiltInPort.GameLists).SequenceEqual([false, true, true, false, false]));
        bool same = Enumerable.Range(0, NumberedFrames.Count).All(x => NumberedFrames.Number(Text(NumberedFrames.Numbered(x)).TrimEnd(';')) == x);
        Check("every test frame is recognised", same && NumberedFrames.Number("PowerNotch=1.0,BrakeNot") < 0 && Text(NumberedFrames.Numbered(66)) == "PowerNotch=2.5,BrakeNotch=1;");
    }

    private static void Traffic(Client client, SerialDevice device)
    {
        Check("the device is accepted", client.Status == 0);
        Check("the device descriptor", client.Control([0x80, 6, 0, 1, 0, 0, 18, 0], 18).Data.Length == 18);
        Check("a short read of the configuration", client.Control([0x80, 6, 0, 2, 0, 0, 9, 0], 9).Data.Length == 9);
        Check("an unsupported request is refused", client.Control([0x80, 6, 0, 6, 0, 0, 10, 0], 10).Status == -32);
        client.Control([0, 9, 1, 0, 0, 0, 0, 0], 0);
        byte[] settings = [0x00, 0xC2, 0x01, 0x00, 0, 0, 8];
        var written = client.Control([0x21, 0x20, 0, 0, 0, 0, 7, 0], 7, settings);
        Check("the line settings", written is { Status: 0, Length: 7 } && device.LineCoding == "115200 8N1" && client.Control([0xA1, 0x21, 0, 0, 0, 0, 7, 0], 7).Data.SequenceEqual(settings));

        device.Offer(NumberedFrames.Numbered(1));
        Check("nothing is kept for a closed port", device.Dropped == 1);
        uint notify = client.Submit(CdcDescriptors.Notify, true, 16);
        Check("the line state is reported", client.Receive() is var state && state.Sequence == notify && state.Data.Length == 10 && state.Data[8] == 3);
        notify = client.Submit(CdcDescriptors.Notify, true, 16);
        uint read = client.Submit(CdcDescriptors.DataIn, true, 4096);
        WaitFor(() => device.PortOpen);
        device.Offer(NumberedFrames.Numbered(2));
        var frame = client.Receive();
        Check("a frame arrives whole", frame.Sequence == read && Text(frame.Data) == Text(NumberedFrames.Numbered(2)));

        // The driver cancelled the read although the reply was on its way, because the buffer of the program was full.
        Check("a crossed cancel is answered", client.Unlink(read).Status == 0);
        device.Offer(NumberedFrames.Numbered(3));
        device.Offer(NumberedFrames.Numbered(4));
        Check("the port stays open while only the read is cancelled", device.PortOpen);
        client.Submit(CdcDescriptors.DataIn, true, 4096);
        Check("the cancelled frame comes first", Text(client.Receive().Data) == Text(NumberedFrames.Numbered(2)) && device.Resent == 1);
        client.Submit(CdcDescriptors.DataIn, true, 10);
        client.Submit(CdcDescriptors.DataIn, true, 4096);
        Check("then the newest frame, also in parts", Text(client.Receive().Data) + Text(client.Receive().Data) == Text(NumberedFrames.Numbered(4)) && device.Replaced == 1);

        uint write = client.Submit(CdcDescriptors.DataOut, false, 3, [1, 2, 3]);
        Check("writes are accepted", client.Receive() is var reply && reply.Sequence == write && reply.Length == 3 && device.ReceivedBytes == 3);

        read = client.Submit(CdcDescriptors.DataIn, true, 4096);
        Check("a waiting read is cancelled", client.Unlink(read).Status == -104 && device.PortOpen);
        device.Offer(NumberedFrames.Numbered(5));
        Check("cancelling both closes the port", client.Unlink(notify).Status == -104 && !device.PortOpen);
        client.Submit(CdcDescriptors.DataIn, true, 4096);
        WaitFor(() => device.PortOpen);
        device.Offer(NumberedFrames.Numbered(6));
        Check("the next program gets no old frame", Text(client.Receive().Data) == Text(NumberedFrames.Numbered(6)));

        // The port is closed right after the line state was delivered: only the read is left to cancel.
        client.Submit(CdcDescriptors.Notify, true, 16);
        client.Receive();
        read = client.Submit(CdcDescriptors.DataIn, true, 4096);
        Check("closing early is noticed", client.Unlink(read).Status == -104 && !device.PortOpen);
        // After sleep only the notifications come back.
        notify = client.Submit(CdcDescriptors.Notify, true, 16);
        client.Receive();
        notify = client.Submit(CdcDescriptors.Notify, true, 16);
        WaitFor(() => device.WithoutRead > TimeSpan.Zero);
        Check("an open port without reads is noticed", device.PortOpen && device.WithoutRead > TimeSpan.Zero);
        Check("closing it ends that", client.Unlink(notify).Status == -104 && !device.PortOpen && device.WithoutRead == TimeSpan.Zero);
        client.Submit(CdcDescriptors.DataIn, true, 4096);
        WaitFor(() => device.PortOpen);
        Check("a read counts as reading", device.PortOpen && device.WithoutRead == TimeSpan.Zero);
    }

    private static void WaitFor(Func<bool> condition) { for (int i = 0; i < 200 && !condition(); i++) Thread.Sleep(10); }

    private static string Text(byte[] data) => Encoding.ASCII.GetString(data);

    private static void Check(string name, bool result)
    {
        if (!result) throw new Exception(name);
    }

    private readonly record struct Answer(uint Sequence, int Status, int Length, byte[] Data);

    private sealed class Client : IDisposable
    {
        private readonly TcpClient connection;
        private readonly NetworkStream stream;
        private readonly HashSet<uint> inputs = [];
        private uint sequence;

        public Client(int port, string busId)
        {
            connection = new TcpClient("127.0.0.1", port) { NoDelay = true };
            stream = connection.GetStream();
            stream.ReadTimeout = 5000;
            var request = new byte[40];
            new byte[] { 1, 0x11, 0x80, 3 }.CopyTo(request, 0);
            Encoding.ASCII.GetBytes(busId, request.AsSpan(8));
            stream.Write(request);
            Status = (int)BinaryPrimitives.ReadUInt32BigEndian(Read(8).AsSpan(4));
            if (Status == 0) Check("the import reply names the device", Text(Read(312)[256..288]).TrimEnd('\0') == busId);
        }

        public int Status { get; }

        public Answer Control(byte[] setup, int length, byte[] data = null)
        {
            Submit(0, (setup[0] & 0x80) != 0, length, data, setup);
            return Receive();
        }

        public uint Submit(uint endpoint, bool input, int length, byte[] data = null, byte[] setup = null)
        {
            var header = Header(1);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12), input ? 1u : 0);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), endpoint);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24), length);
            setup?.CopyTo(header, 40);
            if (input) inputs.Add(sequence);
            stream.Write([.. header, .. data ?? []]);
            return sequence;
        }

        public Answer Unlink(uint victim)
        {
            var header = Header(2);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), victim);
            stream.Write(header);
            return Receive();
        }

        public Answer Receive()
        {
            byte[] header = Read(48);
            uint answered = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24));
            bool data = BinaryPrimitives.ReadUInt32BigEndian(header) == 3 && inputs.Contains(answered);
            return new Answer(answered, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)), length, data ? Read(length) : []);
        }

        private byte[] Header(uint command)
        {
            var header = new byte[48];
            BinaryPrimitives.WriteUInt32BigEndian(header, command);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), ++sequence);
            return header;
        }

        private byte[] Read(int length)
        {
            var data = new byte[length];
            stream.ReadExactly(data);
            return data;
        }

        public void Dispose() { connection.Dispose(); }
    }
}
