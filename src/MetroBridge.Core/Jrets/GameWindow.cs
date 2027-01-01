using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MetroBridge.Jrets
{
    public static class GameWindow
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        public static bool IsForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint processId);
            if (processId == 0) return false;
            try
            {
                using (var process = Process.GetProcessById((int)processId))
                    return process.ProcessName.Equals("JREAST_TrainSimulator", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
