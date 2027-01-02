using System;
using System.Collections.Generic;
using System.Linq;
using System.Buffers.Binary;
using System.Diagnostics;

namespace MetroBridge;

internal readonly record struct Submit(uint Sequence, bool In, uint Endpoint, int Length, byte[] Setup, byte[] Data);

/// <summary>
/// The adapter as Windows sees it: answers USB requests and hands out frames. It knows nothing about sockets, so the self-test
/// can drive it over any connection.
/// </summary>
internal sealed class SerialDevice(string serial, Action<string> log)
{
    private const int Stall = -32, ConnectionReset = -104;
    private readonly object sync = new();
    private readonly List<(uint Sequence, int Length)> reads = [], notifications = [];
    private Action<byte[]> send;
    private byte[] lineCoding = [0x80, 0x25, 0, 0, 0, 0, 8];
    private byte configuration;
    private bool linesReported;
    // Data that already went out once, or the rest of a frame that did not fit. It goes before the next frame.
    private byte[] first;
    private byte[] waiting;
    private (uint Sequence, byte[] Data)? lastRead;
    private uint? lastNotification;
    // Set while the port asks for notifications but has not read since it was opened.
    private long? openedWithoutRead;

    public bool PortOpen { get; private set; }
    /// <summary>
    /// How long the port has been open without a single read. Normally the first read comes at once. After sleep usbser.sys asks for
    /// notifications again but not for data, and the program has to open the port again.
    /// </summary>
    public TimeSpan WithoutRead { get { lock (sync) return openedWithoutRead is { } since ? Stopwatch.GetElapsedTime(since) : TimeSpan.Zero; } }
    public string LineCoding { get; private set; } = "";
    public int Sent { get; private set; }
    public int Resent { get; private set; }
    public int Replaced { get; private set; }
    public int Dropped { get; private set; }
    public int ReceivedBytes { get; private set; }

    public void Attach(Action<byte[]> connection) { lock (sync) { Reset(); send = connection; } }

    public void Detach() { lock (sync) { Reset(); send = null; } }

    private void Reset()
    {
        reads.Clear();
        notifications.Clear();
        PortOpen = linesReported = false;
        first = waiting = null;
        lastRead = null;
        lastNotification = null;
        openedWithoutRead = null;
        configuration = 0;
        LineCoding = "";
    }

    /// <summary>Sends a frame, or keeps it until the program reads again. Only the newest frame is kept: older ones are out of date.</summary>
    public void Offer(byte[] frame)
    {
        lock (sync)
        {
            if (!PortOpen) { Dropped++; return; }
            if (waiting != null && Replaced++ == 0) log("the program does not read; only the newest frame is kept");
            waiting = frame;
            CompleteReads();
        }
    }

    public void OnSubmit(Submit request)
    {
        lock (sync)
        {
            switch (request.Endpoint)
            {
                case 0:
                    byte[] reply = Control(request.Setup, request.Data);
                    Reply(request.Sequence, reply == null ? Stall : 0, request.In ? reply ?? [] : [], request.In || reply == null ? null : request.Data.Length);
                    ReportLines();
                    break;
                case CdcDescriptors.DataOut when !request.In:
                    ReceivedBytes += request.Data.Length;
                    Reply(request.Sequence, 0, [], request.Data.Length);
                    break;
                case CdcDescriptors.DataIn when request.In:
                    Open();
                    openedWithoutRead = null;
                    reads.Add((request.Sequence, request.Length));
                    CompleteReads();
                    break;
                case CdcDescriptors.Notify when request.In:
                    Open();
                    notifications.Add((request.Sequence, request.Length));
                    ReportLines();
                    break;
                default:
                    Reply(request.Sequence, Stall, []);
                    break;
            }
        }
    }

    public void OnUnlink(uint sequence, uint victim)
    {
        lock (sync)
        {
            // usbip-win2 drops the data when it cancels a read whose reply is already on its way (issue 223).
            bool crossed = lastRead?.Sequence == victim;
            if (crossed)
            {
                first = [.. lastRead.Value.Data, .. first ?? []];
                lastRead = null;
                Resent++;
                log($"read {victim} was cancelled while its reply was on the way; its {first.Length} bytes go out again");
            }
            bool removed = reads.RemoveAll(x => x.Sequence == victim) > 0;
            bool readCancelled = crossed || removed;
            bool notifyRemoved = notifications.RemoveAll(x => x.Sequence == victim) > 0;
            // While its buffer is full, usbser.sys cancels only its read and keeps asking for notifications. It asks for neither
            // once the port is closed.
            if ((readCancelled || notifyRemoved || lastNotification == victim) && PortOpen && reads.Count == 0 && notifications.Count == 0)
            {
                PortOpen = linesReported = false;
                first = waiting = null;
                lastRead = null;
                openedWithoutRead = null;
                log("the port was closed");
            }
            var message = Header(4, sequence);
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(20), removed || notifyRemoved ? ConnectionReset : 0);
            send?.Invoke(message);
        }
    }

    private void Open()
    {
        if (PortOpen) return;
        PortOpen = true;
        openedWithoutRead = Stopwatch.GetTimestamp();
        log($"the port was opened ({LineCoding})");
    }

    private void CompleteReads()
    {
        while (reads.Count > 0 && (first ?? waiting) is { } data)
        {
            var (sequence, length) = reads[0];
            reads.RemoveAt(0);
            if (first == null) waiting = null;
            byte[] part = data.Length <= length ? data : data[..length];
            first = data.Length <= length ? null : data[length..];
            lastRead = (sequence, part);
            Reply(sequence, 0, part);
            if (first == null) Sent++;
        }
    }

    // Tells the program once that the other side is ready (DCD and DSR on).
    private void ReportLines()
    {
        if (linesReported || configuration == 0 || notifications.Count == 0) return;
        var (sequence, length) = notifications[0];
        notifications.RemoveAt(0);
        byte[] state = [0xA1, 0x20, 0, 0, 0, 0, 2, 0, 3, 0];
        lastNotification = sequence;
        linesReported = true;
        Reply(sequence, 0, state.Length <= length ? state : state[..length]);
    }

    /// <summary>Answers a request to the control endpoint. Null means that it is not supported.</summary>
    private byte[] Control(byte[] setup, byte[] data)
    {
        int length = setup[6] | setup[7] << 8;
        byte[] reply;
        switch (setup[0], setup[1])
        {
            case (0x80, 6):
                reply = setup[3] switch { 1 => CdcDescriptors.Device(), 2 => CdcDescriptors.Configuration(), 3 => CdcDescriptors.Text(setup[2], serial), _ => null };
                break;
            case (0x80 or 0x81 or 0x82, 0): reply = [0, 0]; break;
            case (0x80, 8): reply = [configuration]; break;
            case (0x81, 10): reply = [0]; break;
            case (0x00, 9): configuration = setup[2]; reply = []; break;
            case (0x00, 5) or (0x01, 11) or (0x00 or 0x01 or 0x02, 1 or 3): reply = []; break;
            case (0x21, 0x20) when data.Length >= 7:
                lineCoding = data[..7];
                string settings = $"{BinaryPrimitives.ReadInt32LittleEndian(data)} {data[6]}{"NOEMS"[Math.Min((int)data[5], 4)]}{data[4] switch { 0 => "1", 1 => "1.5", _ => "2" }}";
                if (settings != LineCoding) log($"line settings {settings}");
                LineCoding = settings;
                reply = [];
                break;
            case (0xA1, 0x21): reply = lineCoding; break;
            case (0x21, 0x22): log($"DTR {setup[2] & 1}, RTS {setup[2] >> 1 & 1}"); reply = []; break;
            case (0x21, 0x23): reply = []; break;
            default: reply = null; break;
        }
        return reply?.Length > length ? reply[..length] : reply;
    }

    private void Reply(uint sequence, int status, byte[] data, int? length = null)
    {
        byte[] message = [.. Header(3, sequence), .. data];
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(20), status);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(24), length ?? data.Length);
        send?.Invoke(message);
    }

    private static byte[] Header(uint command, uint sequence)
    {
        var header = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(header, command);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), sequence);
        return header;
    }
}
