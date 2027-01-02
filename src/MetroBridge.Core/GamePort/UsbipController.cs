using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MetroBridge;

internal sealed record ImportedDevice(int Port, string Host, string Service, string BusId, ushort VendorId, ushort ProductId, bool Events);

/// <summary>
/// The virtual USB controller of usbip-win2 0.9.8.1 (include/usbip/vhci.h). Every call except <see cref="Devices"/> names the
/// own server, so the devices of SerialLoom and HIDMaestro stay connected.
/// </summary>
internal sealed class UsbipController : IDisposable
{
    private const string Host = "127.0.0.1";
    private const int InvalidParameter = 87, NotConnected = 1167;
    private const int LocationSize = 1100, DeviceSize = 1132, PluginSize = 1124, StopSize = 1108;
    private readonly SafeFileHandle handle;

    private UsbipController(SafeFileHandle handle, string path) { this.handle = handle; Path = path; }

    public string Path { get; }

    public static UsbipController Open()
    {
        var id = new Guid("B4030C06-DC5F-4FCC-87EB-E5515A0935C0");
        Check(CM_Get_Device_Interface_List_Size(out uint length, in id, null, 0));
        var list = new char[length];
        Check(CM_Get_Device_Interface_List(in id, null, list, length, 0));
        string[] paths = new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (paths.Length == 0) throw new InvalidOperationException(Strings.Current.Get("error.usbip"));
        var handle = CreateFile(paths[0], 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        return new UsbipController(handle, paths[0]);

        static void Check(uint result) { if (result != 0) throw new InvalidOperationException($"configuration manager error {result}"); }
    }

    public void Dispose() { handle.Dispose(); }

    /// <summary>Changes nothing. The driver refuses it when its structures have another size, so it shows that the versions match.</summary>
    public List<ImportedDevice> Devices()
    {
        var buffer = new byte[4 + 64 * DeviceSize];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, 4 + DeviceSize);
        int size = Control(2, buffer, 4, buffer.Length) - 4;
        if (size < 0 || size % DeviceSize != 0) throw new InvalidDataException($"the driver returned {size + 4} bytes, which is not a list of {DeviceSize}-byte devices");
        var devices = new List<ImportedDevice>();
        for (int at = 4; at < size + 4; at += DeviceSize)
        {
            var device = buffer.AsSpan(at, DeviceSize);
            var properties = device[LocationSize..];
            devices.Add(new ImportedDevice(BinaryPrimitives.ReadInt32LittleEndian(device), Text(device.Slice(72, 1025)), Text(device.Slice(40, 32)), Text(device.Slice(8, 32)),
                BinaryPrimitives.ReadUInt16LittleEndian(properties[8..]), BinaryPrimitives.ReadUInt16LittleEndian(properties[10..]), properties[29] != 0));
        }
        return devices;
    }

    /// <summary>Plugs the device of the own server in and returns its port on the virtual hub.</summary>
    public int Attach(int tcpPort)
    {
        var request = Located(PluginSize, tcpPort);
        request[1120] = 1; // wsk_events: the other way to receive can stop Windows with a blue screen (issue 209)
        if (Control(6, request, PluginSize, 8) != 8) throw new InvalidDataException("unexpected reply to the attach request");
        return BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(4));
    }

    /// <summary>Unplugs the device of the own server, if there is one.</summary>
    public bool Detach(int tcpPort)
    {
        Settle();
        var own = Devices().Where(x => x.Host == Host && x.Service == tcpPort.ToString() && x.BusId == UsbipServer.BusId).ToList();
        foreach (var device in own)
        {
            // Zero and less would unplug the devices of every program.
            if (device.Port <= 0) throw new InvalidDataException($"hub port {device.Port}");
            var request = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), device.Port);
            try { Control(1, request, request.Length, 0); }
            catch (Win32Exception e) when (e.NativeErrorCode == NotConnected) { }
        }
        return own.Count > 0;
    }

    /// <summary>
    /// Waits until the driver has finished every earlier request to plug in or unplug, such as its own one after a lost
    /// connection. It unplugs a hub port that cannot exist: the driver works through these requests in order and refuses this one.
    /// </summary>
    private void Settle()
    {
        var request = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), int.MaxValue);
        try { Control(1, request, request.Length, 0); }
        catch (Win32Exception e) when (e.NativeErrorCode == InvalidParameter) { }
    }

    /// <summary>After a lost connection the driver keeps trying to connect again for hours. This ends it for the own server.</summary>
    public int StopAttempts(int tcpPort)
    {
        var request = Located(StopSize, tcpPort);
        Control(5, request, StopSize, StopSize);
        return BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(1104));
    }

    private static byte[] Located(int size, int tcpPort)
    {
        var request = new byte[size];
        BinaryPrimitives.WriteInt32LittleEndian(request, size);
        Encoding.ASCII.GetBytes(UsbipServer.BusId, request.AsSpan(12));
        Encoding.ASCII.GetBytes(tcpPort.ToString(), request.AsSpan(44));
        Encoding.ASCII.GetBytes(Host, request.AsSpan(76));
        return request;
    }

    // CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800 + function, METHOD_BUFFERED, FILE_READ_DATA | FILE_WRITE_DATA)
    private int Control(uint function, byte[] buffer, int input, int output)
    {
        if (!DeviceIoControl(handle, 0x22u << 16 | 3u << 14 | (0x800 + function) << 2, buffer, (uint)input, buffer, (uint)output, out uint returned, IntPtr.Zero))
            throw new Win32Exception();
        return (int)returned;
    }

    private static string Text(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes[..bytes.IndexOf((byte)0)]);

    /// <summary>The COM port that Windows made for the device with this serial number, or null while it is not there.</summary>
    public static string PortName(string serial)
    {
        string root = $@"SYSTEM\CurrentControlSet\Enum\USB\VID_{CdcDescriptors.VendorId:X4}&PID_{CdcDescriptors.ProductId:X4}";
        using var device = Registry.LocalMachine.OpenSubKey($@"{root}\{serial}");
        if (device?.GetValue("ParentIdPrefix") is not string prefix) return null;
        using var parameters = Registry.LocalMachine.OpenSubKey($@"{root}&MI_00\{prefix}&0000\Device Parameters");
        if (parameters?.GetValue("PortName") is not string name) return null;
        using var present = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        return present != null && present.GetValueNames().Any(x => Equals(present.GetValue(x), name)) ? name : null;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static extern uint CM_Get_Device_Interface_List_Size(out uint length, in Guid id, string device, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static extern uint CM_Get_Device_Interface_List(in Guid id, string device, [Out] char[] buffer, uint length, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint inputSize, byte[] output, uint outputSize, out uint returned, IntPtr overlapped);
}
