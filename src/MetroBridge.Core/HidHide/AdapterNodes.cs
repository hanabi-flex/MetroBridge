using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MetroBridge
{
    /// <summary>The names by which HidHide knows the adapter and this program. They can be found while the adapter is hidden.</summary>
    public static class AdapterNodes
    {
        private const int Success = 0, BufferTooSmall = 0x1A, AccessDenied = 5;
        private const int MaximumIdLength = 200;

        /// <summary>The HID device of every adapter that is plugged in, and the USB device above it.</summary>
        public static IReadOnlyList<string> Find()
        {
            var result = new List<string>();
            foreach (string path in Interfaces())
            {
                // An adapter that is unplugged in the meantime has no id any more.
                string id = InstanceId(path);
                if (id == null || CM_Locate_DevNode(out uint node, id, 0) != Success) continue;
                while (id != null && id.Contains(Joystick.SupportedHardware, StringComparison.OrdinalIgnoreCase))
                {
                    if (!result.Contains(id, StringComparer.OrdinalIgnoreCase)) result.Add(id);
                    id = CM_Get_Parent(out node, node, 0) == Success ? InstanceId(node) : null;
                }
            }
            return result;
        }

        public static bool IsDenied() => Interfaces().Any(path =>
        {
            using var handle = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            return handle.IsInvalid && Marshal.GetLastWin32Error() == AccessDenied;
        });

        /// <summary>The path of the running executable as the kernel names it, which is what the driver of HidHide compares.</summary>
        public static string ApplicationPath()
        {
            const uint NativeName = 1;
            var buffer = new char[32768];
            uint length = (uint)buffer.Length;
            if (!QueryFullProcessImageName(GetCurrentProcess(), NativeName, buffer, ref length)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new string(buffer, 0, (int)length);
        }

        private static string[] Interfaces()
        {
            HidD_GetHidGuid(out var hid);
            while (true)
            {
                int error = CM_Get_Device_Interface_List_Size(out uint length, ref hid, null, 0);
                var buffer = new char[length];
                if (error == Success) error = CM_Get_Device_Interface_List(ref hid, null, buffer, length, 0);
                // A device was plugged in between the two calls.
                if (error == BufferTooSmall) continue;
                if (error != Success) throw new IOException(Strings.Current.Format("error.hid.search", ("code", error)));
                return new string(buffer).Split('\0').Where(path => path.Contains(Joystick.SupportedHardware, StringComparison.OrdinalIgnoreCase)).ToArray();
            }
        }

        private static string InstanceId(string path)
        {
            var key = new PropertyKey { Category = new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), Id = 256 };
            var buffer = new byte[(MaximumIdLength + 1) * sizeof(char)];
            uint size = (uint)buffer.Length;
            return CM_Get_Device_Interface_Property(path, ref key, out _, buffer, ref size, 0) == Success
                ? Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0') : null;
        }

        private static string InstanceId(uint node)
        {
            var buffer = new char[MaximumIdLength + 1];
            return CM_Get_Device_ID(node, buffer, (uint)buffer.Length, 0) == Success ? new string(buffer).TrimEnd('\0') : null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Category; public uint Id; }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_Size(out uint length, ref Guid category, string device, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List(ref Guid category, string device, [Out] char[] buffer, uint length, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_PropertyW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_Property(string path, ref PropertyKey key, out uint type, byte[] buffer, ref uint size, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID(uint node, [Out] char[] buffer, uint length, uint flags);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    }
}
