using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MetroBridge.App.Services;

/// <summary>Keeps one MetroBridge per Windows session, because two would overwrite each other's settings.</summary>
internal static partial class SingleInstance
{
    private const int TimeoutMs = 20000;
    private static Mutex mutex;

    /// <summary>
    /// Returns false after showing the window that is already open. A copy that is closing may still be removing
    /// the virtual controller, so this waits for it. An elevated restart always replaces the copy that started it.
    /// </summary>
    public static bool Acquire(bool replace)
    {
        var clock = Stopwatch.StartNew();
        while (!TryOwn())
        {
            if (!replace && ShowExisting() || clock.ElapsedMilliseconds > TimeoutMs) return false;
        }
        return true;
    }

    public static bool IsAnotherRunning()
    {
        using var current = Process.GetCurrentProcess();
        bool found = false;
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
            using (process) found |= process.Id != current.Id && process.SessionId == current.SessionId;
        return found;
    }

    private static bool TryOwn()
    {
        try
        {
            mutex ??= new Mutex(false, @"Local\MetroBridge.ControllerBridge");
            return mutex.WaitOne(250);
        }
        catch (AbandonedMutexException) { return true; }
        catch (UnauthorizedAccessException)
        {
            // The open copy runs as administrator.
            Thread.Sleep(250);
            return false;
        }
    }

    private static bool ShowExisting()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                if (process.Id == current.Id || process.SessionId != current.SessionId || process.MainWindowHandle == 0) continue;
                if (IsIconic(process.MainWindowHandle)) ShowWindow(process.MainWindowHandle, 9);
                SetForegroundWindow(process.MainWindowHandle);
                return true;
            }
        }
        return false;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
}
