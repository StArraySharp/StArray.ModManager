using System.Runtime.InteropServices;
using StArray.ModManager.Runtime;

namespace CrossPlatformMod;

internal static partial class Platform
{
    public static string Read(IModContext context)
    {
        // The same desktop DLL can be used on all three systems. Resolve native imports
        // only after checking the OS.
        if (OperatingSystem.IsWindows()) return $"Windows uptime (ms): {GetTickCount64()}";
        if (OperatingSystem.IsLinux()) return $"Linux user ID: {GetLinuxUserId()}";
        if (OperatingSystem.IsMacOS()) return $"macOS user ID: {GetMacUserId()}";
        throw new PlatformNotSupportedException("This sample supports Windows, Linux, macOS and Android.");
    }

    [LibraryImport("kernel32.dll")]
    private static partial ulong GetTickCount64();

    [LibraryImport("libc.so.6", EntryPoint = "getuid")]
    private static partial uint GetLinuxUserId();

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "getuid")]
    private static partial uint GetMacUserId();
}
