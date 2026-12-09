using System.Runtime.InteropServices;

namespace StArray.ModManager.Remake.Tests;

internal static unsafe class NativeHookTestCode
{
    internal static SeamCooperativeCoordinator GraphicsCoordinator { get; } = new();

    internal static nint AllocateByteReader()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            Assert.Ignore("The native test fixture uses x64 machine instructions.");
        nuint size = (nuint)Environment.SystemPageSize;
        nint code = OperatingSystem.IsWindows() ? VirtualAlloc(0, size, 0x3000, 0x04) : mmap(0, size, 3, 0x22, -1, 0);
        if (code == 0 || code == -1) throw new InvalidOperationException("Executable fixture allocation failed.");
        new Span<byte>((void*)code, 32).Fill(0x90);
        new byte[] { 0x0f, 0xb6, OperatingSystem.IsWindows() ? (byte)0x01 : (byte)0x07, 0x90, 0x90, 0xc3 }
            .CopyTo(new Span<byte>((void*)code, 6));
        if (OperatingSystem.IsWindows())
        {
            if (!VirtualProtect(code, size, 0x20, out _) || !FlushInstructionCache(GetCurrentProcess(), code, size))
                throw new InvalidOperationException("Executable fixture protection failed.");
        }
        else if (mprotect(code, size, 5) != 0) throw new InvalidOperationException("Executable fixture protection failed.");
        // Match the production dispatcher's process-lifetime target/trampoline contract.
        return code;
    }

    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint address, nuint size, uint protection, out uint previous);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint address, nuint size);
    [DllImport("libc")] private static extern nint mmap(nint address, nuint size, int protection, int flags, int descriptor, nint offset);
    [DllImport("libc")] private static extern int mprotect(nint address, nuint size, int protection);
}
