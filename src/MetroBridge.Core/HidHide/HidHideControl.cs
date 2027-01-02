using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MetroBridge
{
    public enum HidHideItem { Applications, Devices, Active, Inverse }

    /// <summary>The settings of HidHide as its driver exchanges them: lists as MULTI_SZ, switches as one byte.</summary>
    public interface IHidHideControl : IDisposable
    {
        byte[] Read(HidHideItem item);
        void Write(HidHideItem item, byte[] value);
    }

    public sealed class HidHideUnavailableException(HidHideState state) : Exception
    {
        public HidHideState State { get; } = state;
    }

    /// <summary>
    /// The control device of HidHide, which every user may open. Only one program can have it open, so nothing else changes
    /// the settings between a read and a write.
    /// </summary>
    public sealed class HidHideDriver : IHidHideControl
    {
        private const int FileNotFound = 2, PathNotFound = 3, AccessDenied = 5, SharingViolation = 32;
        private const int MaximumListSize = 4 * 1024 * 1024;
        private readonly SafeFileHandle handle;

        private HidHideDriver(SafeFileHandle handle) { this.handle = handle; }

        public static HidHideDriver Open()
        {
            for (int attempt = 1; ; attempt++)
            {
                var handle = CreateFile(@"\\.\HidHide", 0x80000000, 7, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
                if (!handle.IsInvalid) return new HidHideDriver(handle);
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (error is FileNotFound or PathNotFound) throw new HidHideUnavailableException(HidHideState.NotInstalled);
                if (error is not (AccessDenied or SharingViolation)) throw new Win32Exception(error);
                // Another copy of MetroBridge only needs it for a moment, the HidHide client as long as it is open.
                if (attempt == 5) throw new HidHideUnavailableException(HidHideState.InUse);
                Thread.Sleep(50);
            }
        }

        public byte[] Read(HidHideItem item)
        {
            uint size = 1;
            if (item is HidHideItem.Applications or HidHideItem.Devices)
            {
                Control(Code(item, false), null, null, out size);
                if (size is 0 or > MaximumListSize) throw new InvalidDataException(Strings.Current.Get("error.hidhide.list"));
            }
            var buffer = new byte[size];
            Control(Code(item, false), null, buffer, out uint returned);
            return buffer[..(int)Math.Min(returned, size)];
        }

        public void Write(HidHideItem item, byte[] value) { Control(Code(item, true), value, null, out _); }

        public void Dispose() { handle.Dispose(); }

        // CTL_CODE(32769, function, METHOD_BUFFERED, FILE_READ_DATA). Each setting has a function to read it, followed by one to write it.
        private static uint Code(HidHideItem item, bool write)
        {
            uint function = 2048 + item switch
            {
                HidHideItem.Applications => 0u,
                HidHideItem.Devices => 2u,
                HidHideItem.Active => 4u,
                HidHideItem.Inverse => 6u,
                _ => throw new ArgumentOutOfRangeException(nameof(item))
            };
            return 32769u << 16 | 1u << 14 | (write ? function + 1 : function) << 2;
        }

        private void Control(uint code, byte[] input, byte[] output, out uint returned)
        {
            if (!DeviceIoControl(handle, code, input, (uint)(input?.Length ?? 0), output, (uint)(output?.Length ?? 0), out returned, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint inputSize, byte[] output, uint outputSize, out uint returned, IntPtr overlapped);
    }
}
