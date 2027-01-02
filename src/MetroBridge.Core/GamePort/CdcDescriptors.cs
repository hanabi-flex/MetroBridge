using System;
using System.Text;

namespace MetroBridge;

/// <summary>
/// The descriptors of a USB serial adapter (CDC-ACM). The interface association makes Windows load its own usbccgp.sys and
/// usbser.sys, and usbser.sys creates the COM port.
/// </summary>
internal static class CdcDescriptors
{
    public const ushort VendorId = 0x1209, Revision = 0x0100;
#if TEST_USB_ID
    /// <summary>The test ID of pid.codes, for private testing only. A build with it must not be given to anybody.</summary>
    public const ushort ProductId = 0x0001;
    /// <summary>Of the prototype, so that computers it was tested on keep their COM port.</summary>
    public const string Serial = "MBPROTO0001";
    public static bool MayBeUsed => true;
#else
    /// <summary>Requested from pid.codes in https://github.com/pidcodes/pidcodes.github.com/pull/1534.</summary>
    public const ushort ProductId = 0x4D54;
    /// <summary>Windows gives a device with the same serial number the same COM port again.</summary>
    public const string Serial = "METROBRIDGE0001";
    /// <summary>Becomes true once the request is accepted. Until then the built-in port is hidden.</summary>
    public static bool MayBeUsed => false;
#endif
    public const uint DataOut = 1, DataIn = 2, Notify = 3;

    public static byte[] Device() =>
    [
        18, 1, 0x00, 0x02, 0xEF, 0x02, 0x01, 64,
        VendorId & 0xFF, VendorId >> 8, ProductId & 0xFF, ProductId >> 8, Revision & 0xFF, Revision >> 8,
        1, 2, 3, 1
    ];

    public static byte[] Configuration()
    {
        byte[] descriptor =
        [
            9, 2, 0, 0, 2, 1, 0, 0x80, 50,      // configuration; the total length follows below
            8, 11, 0, 2, 2, 2, 1, 0,            // interfaces 0 and 1 are one serial function
            9, 4, 0, 0, 1, 2, 2, 1, 0,          // interface 0: control
            5, 0x24, 0, 0x10, 0x01,             // CDC 1.10
            5, 0x24, 1, 0, 1,                   // no call management, data on interface 1
            4, 0x24, 2, 2,                      // line coding and control lines
            5, 0x24, 6, 0, 1,                   // union of interfaces 0 and 1
            7, 5, 0x80 | (byte)Notify, 3, 16, 0, 16,
            9, 4, 1, 0, 2, 10, 0, 0, 0,         // interface 1: data
            7, 5, (byte)DataOut, 2, 64, 0, 0,
            7, 5, 0x80 | (byte)DataIn, 2, 64, 0, 0
        ];
        descriptor[2] = (byte)descriptor.Length;
        return descriptor;
    }

    public static byte[] Text(int index, string serial)
    {
        if (index == 0) return [4, 3, 0x09, 0x04];
        string text = index switch { 1 => "MetroBridge", 2 => "MetroBridge serial port", 3 => serial, _ => null };
        if (text == null) return null;
        byte[] characters = Encoding.Unicode.GetBytes(text);
        return [(byte)(characters.Length + 2), 3, .. characters];
    }
}
