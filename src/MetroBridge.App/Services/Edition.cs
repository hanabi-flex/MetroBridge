using System;
using System.Runtime.InteropServices;

namespace MetroBridge.App.Services;

/// <summary>Tells the installed edition (MSIX) from the portable folder.</summary>
internal static partial class Edition
{
    private const int InsufficientBuffer = 122;
    private static readonly string applicationId = FindApplicationId();

    public static bool IsInstalled => applicationId != null;

    /// <summary>
    /// What to start for another copy of this program. Windows gives the installed edition its package only when it is
    /// started by its application id.
    /// </summary>
    public static string StartPath => IsInstalled ? @"shell:AppsFolder\" + applicationId : Environment.ProcessPath;

    private static string FindApplicationId()
    {
        uint length = 0;
        if (GetCurrentApplicationUserModelId(ref length, null) != InsufficientBuffer) return null;
        var id = new char[length];
        return GetCurrentApplicationUserModelId(ref length, id) == 0 ? new string(id, 0, (int)length - 1) : null;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentApplicationUserModelId(ref uint length, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] id);
}
