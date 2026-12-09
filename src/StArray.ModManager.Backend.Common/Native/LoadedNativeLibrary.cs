using System.Runtime.InteropServices;

namespace StArray.ModManager.Backend.Common.Native;

/// <summary>Acquires an owned reference only to an already loaded native module.</summary>
public static class LoadedNativeLibrary
{
    public static bool TryAcquire(string pathOrName, out nint handle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathOrName);
        if (OperatingSystem.IsWindows()) return GetModuleHandleExW(0, pathOrName, out handle);
        if (OperatingSystem.IsAndroid()) handle = AndroidOpen(pathOrName, 2 | 4);
        else if (OperatingSystem.IsLinux()) handle = LinuxOpen(pathOrName, 2 | 4);
        else throw new PlatformNotSupportedException("Loaded-module probing supports Windows, Linux and Android.");
        return handle != 0;
    }

    /// <summary>Balances one successful TryAcquire. Never pass a module base address here.</summary>
    public static void Release(nint handle)
    {
        if (handle == 0) return;
        if (OperatingSystem.IsWindows()) NativeLibrary.Free(handle);
        else if (OperatingSystem.IsAndroid()) AndroidClose(handle);
        else if (OperatingSystem.IsLinux()) LinuxClose(handle);
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetModuleHandleExW(uint flags, string moduleName, out nint module);
    [DllImport("libdl.so.2", EntryPoint = "dlopen")] private static extern nint LinuxOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libdl.so.2", EntryPoint = "dlclose")] private static extern int LinuxClose(nint handle);
    [DllImport("libdl.so", EntryPoint = "dlopen")] private static extern nint AndroidOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libdl.so", EntryPoint = "dlclose")] private static extern int AndroidClose(nint handle);
}
