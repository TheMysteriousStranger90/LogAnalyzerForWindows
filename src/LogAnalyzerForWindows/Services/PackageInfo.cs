using System.Runtime.InteropServices;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Whether the process runs as a packaged (MSIX, Store) application.
/// </summary>
internal static partial class PackageInfo
{
    private const int AppModelErrorNoPackage = 15700;

    private static readonly Lazy<bool> IsPackagedValue = new(() =>
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
    });

    public static bool IsPackaged => IsPackagedValue.Value;

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
}
