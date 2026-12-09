using System.Reflection;
using System.Runtime.InteropServices;
using StArray.ModManager.Windows.Rendering;
using StArray.ModManager.Backend.Common.Hooks;

namespace ModManager.SeamCompatibilityProbe;

internal static unsafe class Program
{
    private static int _preparedGraphics;

    private static void Main()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            throw new PlatformNotSupportedException("This probe supports Windows/Linux x64.");
        Console.WriteLine($"Environment: {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}; .NET {Environment.Version}");
        foreach (string kind in new[] { "long", "short", "direct-thunk", "indirect-thunk" }) CheckLifecycle(kind);
        CheckMissingCoordinator();
        CheckConcurrentRouting();
        CheckModManagerAdapter();
        CheckGraphicsPreparation();
        Require(Seam.ActiveHookCount == 1 && Seam.RetainedHookCount == 1, "Unexpected retained adapter entries.");
        Console.WriteLine($"PASS: 7 native scenarios; {_preparedGraphics} real graphics entries prepared/released without patching; one adapter entry intentionally retained.");
    }

    private static void CheckLifecycle(string kind)
    {
        using var target = new Target(kind);
        using var coordinator = new SeamCooperativeCoordinator(TimeSpan.FromSeconds(5));
        Pointer original = null!;
        Pointer replacement = value => original(value) + 10;
        var hook = Seam.PrepareUnManaged(target.Entry, replacement, out nint address,
            new SeamOptions { PatchCoordinator = coordinator });
        try
        {
            original = hook.GetOriginal<Pointer>();
            Require(address == hook.OriginalAddress && !hook.IsInstalled, "Prepare installed an entry.");
            Require(target.Unchanged(), "Prepare changed code.");
            if (kind.EndsWith("thunk")) Require(hook.PatchAddress != target.Entry, "Native thunk was not resolved.");
            using (coordinator.EnterExecution())
                Require(target.Call() == 5 && Call(original) == 5, "Prepared original or target returned the wrong value.");
            hook.Enable();
            byte[] patched = target.Snapshot();
            using (coordinator.EnterExecution())
                Require(target.Call() == 15 && Call(original) == 5, "Replacement/original pointer ABI failed.");
            hook.Disable();
            Require(patched.AsSpan().SequenceEqual(target.Snapshot()), "Disable rewrote entry instructions.");
            using (coordinator.EnterExecution()) Require(target.Call() == 5, "Disable did not select original.");
            hook.Enable();
            hook.Dispose();
            Require(hook.IsInstalled && !hook.IsEnabled && !hook.IsReleased, "Dispose did not retain the disabled route.");
            using (coordinator.EnterExecution())
                Require(target.Call() == 5 && Call(original) == 5, "Dispose invalidated the original.");
            hook.Enable();
            using (coordinator.EnterExecution()) Require(target.Call() == 15, "Enable after Dispose failed.");
            using (hook.Quiesce()) Require(!hook.IsEnabled, "Quiesce did not disable the route.");
            hook.Release();
            Require(target.Unchanged() && target.Call() == 5, "Release did not restore original code.");
            Console.WriteLine($"PASS native {kind}: prepare, pointer original, enable/disable, dispose/re-enable, quiesce, release; overwrite={hook.OverwriteLength}.");
        }
        finally { if (!hook.IsReleased) hook.Release(); }
    }

    private static void CheckMissingCoordinator()
    {
        using var target = new Target("short");
        using var coordinator = new SeamCooperativeCoordinator();
        Pointer replacement = value => *value + 10;
        var hook = Seam.PrepareUnManaged(target.Entry, replacement, out _, new SeamOptions());
        try
        {
            bool rejected = false;
            try { hook.Enable(); }
            catch (InvalidOperationException error) when (error.Message.Contains("ISeamPatchCoordinator")) { rejected = true; }
            Require(rejected && !hook.IsInstalled && target.Unchanged(), "Missing-coordinator protection failed.");
            Console.WriteLine("PASS missing coordinator: first Enable rejected, entry unchanged.");
        }
        finally { hook.Release(coordinator); }
    }

    private static void CheckConcurrentRouting()
    {
        using var target = new Target("short");
        using var coordinator = new SeamCooperativeCoordinator(TimeSpan.FromSeconds(5));
        Pointer original = null!;
        Pointer replacement = value => original(value) + 10;
        var hook = Seam.PrepareUnManaged(target.Entry, replacement, out _, new SeamOptions { PatchCoordinator = coordinator });
        original = hook.GetOriginal<Pointer>();
        using var stop = new CancellationTokenSource();
        using var started = new CountdownEvent(2);
        Task[] callers = [];
        long calls = 0;
        try
        {
            hook.Enable(); // No caller exists during the first entry write.
            byte[] patch = target.Snapshot();
            callers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                using (coordinator.EnterExecution()) Require(target.Call() is 5 or 15, "Invalid initial route result.");
                started.Signal();
                while (!stop.IsCancellationRequested)
                {
                    using (coordinator.EnterExecution()) Require(target.Call() is 5 or 15, "Invalid concurrent route result.");
                    Interlocked.Increment(ref calls);
                }
            })).ToArray();
            Require(started.Wait(TimeSpan.FromSeconds(5)), "Native callers failed to start.");
            for (int index = 0; index < 2000; index++) { hook.Disable(); hook.Enable(); }
            stop.Cancel();
            Require(Task.WaitAll(callers, TimeSpan.FromSeconds(10)), "Native callers failed to stop.");
            Require(calls > 0 && patch.AsSpan().SequenceEqual(target.Snapshot()), "Route switching modified code or did not exercise callers.");
            hook.Release();
            Require(target.Unchanged(), "Concurrent case failed to restore code.");
            Console.WriteLine($"PASS concurrent routing: 2 registered callers, {calls} calls, 2000 disable/enable pairs, entry bytes unchanged during switching.");
        }
        finally
        {
            stop.Cancel();
            bool drained = Task.WaitAll(callers, TimeSpan.FromSeconds(10));
            if (drained && !hook.IsReleased) hook.Release();
            Require(drained, "Callers still execute target; do not release its allocation.");
        }
    }

    private static int Call(Pointer function) { int value = 4; return function(&value); }

    private static void CheckModManagerAdapter()
    {
        using var target = new Target("short");
        var coordinator = new SeamCooperativeCoordinator(); // The adapter keeps this for process lifetime.
        var factory = new SeamNativeHookFactory(coordinator);
        using var first = factory.Create(target.Entry, new Pointer(value => *value + 10));
        Require(Call(first.Original) == 5, "Adapter did not publish Original before Enable.");
        first.Enable();
        using (coordinator.EnterExecution()) Require(target.Call() == 14, "Adapter replacement failed.");
        first.Dispose();
        using (coordinator.EnterExecution()) Require(target.Call() == 5, "Adapter disposal did not forward.");
        using var second = factory.Create(target.Entry, new Pointer(value => *value + 20));
        second.Enable();
        first.Dispose();
        using (coordinator.EnterExecution()) Require(target.Call() == 24, "A retired owner changed the new owner's routing.");
        second.Dispose();
        Console.WriteLine("PASS ModManager adapter: Original publication, owner retirement/reuse, old-owner idempotence, process-retained pass-through.");
    }

    private static void CheckGraphicsPreparation()
    {
        (string Library, string Name, Delegate Callback)[] exports = OperatingSystem.IsWindows()
            ? [("gdi32.dll", "SwapBuffers", new One(_ => 0)),
               ("opengl32.dll", "wglSwapBuffers", new One(_ => 0)),
               ("opengl32.dll", "wglMakeCurrent", new Two((_, _) => 0)),
               ("opengl32.dll", "wglDeleteContext", new One(_ => 0)),
               ("vulkan-1.dll", "vkGetInstanceProcAddr", new GetProc((_, _) => 0)),
               ("vulkan-1.dll", "vkGetDeviceProcAddr", new GetProc((_, _) => 0)),
               ("vulkan-1.dll", "vkQueuePresentKHR", new Two((_, _) => 0))]
            : [("libGL.so.1", "glXSwapBuffers", new SwapGlx((_, _) => { })),
               ("libGL.so.1", "glXMakeCurrent", new Three((_, _, _) => 0)),
               ("libEGL.so.1", "eglSwapBuffers", new Two((_, _) => 0)),
               ("libEGL.so.1", "eglMakeCurrent", new Four((_, _, _, _) => 0)),
               ("libEGL.so.1", "eglDestroySurface", new Two((_, _) => 0)),
               ("libvulkan.so.1", "vkGetInstanceProcAddr", new GetProc((_, _) => 0)),
               ("libvulkan.so.1", "vkGetDeviceProcAddr", new GetProc((_, _) => 0)),
               ("libvulkan.so.1", "vkQueuePresentKHR", new Two((_, _) => 0))];
        foreach (var (library, name, callback) in exports)
        {
            if (!NativeLibrary.TryLoad(library, out nint module)) throw new DllNotFoundException(library);
            try { PrepareGraphics($"{library}!{name}", NativeLibrary.GetExport(module, name), callback); }
            finally { NativeLibrary.Free(module); }
        }
        if (!OperatingSystem.IsWindows()) return;
        var type = typeof(WglGraphicsHook).Assembly.GetType("StArray.ModManager.Windows.Rendering.DirectXMethodProbe", true)!;
        using var probe = (IDisposable)Activator.CreateInstance(type, nonPublic: true)!;
        type.GetMethod("ProbeD3D11", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(probe,
            [new Action<nint>(chain => PrepareSwapChain("DX11", chain))]);
        type.GetMethod("ProbeD3D12", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(probe,
            [new Action<nint>(chain => PrepareSwapChain("DX12", chain)),
             new Action<nint>(queue => PrepareGraphics("DX12.ExecuteCommandLists", Method(queue, 10), new Execute((_, _, _) => { })))]);
    }

    private static nint Method(nint instance, int index) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), index * IntPtr.Size);
    private static void PrepareSwapChain(string label, nint chain)
    {
        PrepareGraphics($"{label}.Present", Method(chain, 8), new Present((_, _, _) => 0));
        PrepareGraphics($"{label}.ResizeBuffers", Method(chain, 13), new Resize((_, _, _, _, _, _) => 0));
        PrepareGraphics($"{label}.Release", Method(chain, 2), new Release(_ => 0));
    }

    private static void PrepareGraphics(string label, nint address, Delegate replacement)
    {
        byte[] before = Read(address, 64);
        using var coordinator = new SeamCooperativeCoordinator();
        var hook = Seam.PrepareUnManaged(address, replacement, out _, new SeamOptions { PatchCoordinator = coordinator });
        try
        {
            Require(!hook.IsInstalled && before.AsSpan().SequenceEqual(Read(address, 64)), "Graphics Prepare changed the entry.");
            Console.WriteLine($"PASS prepare {label}: overwrite={hook.OverwriteLength}, resolvedThunk={hook.PatchAddress != address}; NO entry patch/call.");
            _preparedGraphics++;
        }
        finally { hook.Release(); } // Uninstalled preparation owns only unpublished mappings.
        Require(before.AsSpan().SequenceEqual(Read(address, 64)), "Releasing graphics preparation changed the entry.");
    }

    private static byte[] Read(nint address, int length) { byte[] data = new byte[length]; Marshal.Copy(address, data, 0, length); return data; }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Target : IDisposable
    {
        private readonly nint _allocation;
        private readonly nuint _length = (nuint)Environment.SystemPageSize;
        private readonly byte[] _original;
        internal nint Entry { get; }
        internal Target(string kind)
        {
            _allocation = OperatingSystem.IsWindows() ? VirtualAlloc(0, _length, 0x3000, 0x04) : mmap(0, _length, 3, 0x22, -1, 0);
            if (_allocation == 0 || _allocation == -1) throw new InvalidOperationException("Native allocation failed.");
            Span<byte> code = new((void*)_allocation, (int)_length);
            code.Fill(0x90);
            int offset = kind == "long" ? 16 : 0;
            new byte[] { 0x8b, OperatingSystem.IsWindows() ? (byte)0x01 : (byte)0x07, 0x83, 0xc0, 0x01, 0xc3 }.CopyTo(code[offset..]);
            Entry = _allocation;
            if (kind == "direct-thunk")
            {
                Entry += 256;
                code[256] = 0xe9;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(code[257..], -261);
            }
            else if (kind == "indirect-thunk")
            {
                Entry += 256;
                new byte[] { 0xff, 0x25, 0xfa, 0, 0, 0 }.CopyTo(code[256..]);
                *(nint*)(_allocation + 512) = _allocation;
            }
            _original = Snapshot();
            if (OperatingSystem.IsWindows())
            {
                Require(VirtualProtect(_allocation, _length, 0x20, out _), "Native protection failed.");
                Require(FlushInstructionCache(GetCurrentProcess(), _allocation, _length), "Native instruction cache flush failed.");
            }
            else Require(mprotect(_allocation, _length, 5) == 0, "Native protection failed.");
        }
        internal int Call() { int input = 4; return ((delegate* unmanaged[Cdecl]<int*, int>)Entry)(&input); }
        internal byte[] Snapshot() => Read(_allocation, 1024);
        internal bool Unchanged() => _original.AsSpan().SequenceEqual(Snapshot());
        public void Dispose()
        {
            // Failed cleanup must not free code reachable through a retained hook.
            if (Seam.RetainedHookCount != 0)
            {
                Console.Error.WriteLine("Retaining synthetic target allocation after incomplete hook cleanup.");
                return;
            }
            Require(OperatingSystem.IsWindows() ? VirtualFree(_allocation, 0, 0x8000) : munmap(_allocation, _length) == 0, "Native free failed.");
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Pointer(int* value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int One(nint a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Two(nint a, nint b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Three(nint a, nint b, nint c);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Four(nint a, nint b, nint c, nint d);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void SwapGlx(nint a, nint b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint GetProc(nint a, nint b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Present(nint chain, uint sync, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Resize(nint chain, uint count, uint width, uint height, uint format, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint Release(nint instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Execute(nint queue, uint count, nint* lists);
    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protection);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool VirtualProtect(nint address, nuint size, uint protection, out uint previous);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool VirtualFree(nint address, nuint size, uint freeType);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FlushInstructionCache(nint process, nint address, nuint size);
    [DllImport("libc")] private static extern nint mmap(nint address, nuint size, int protection, int flags, int descriptor, nint offset);
    [DllImport("libc")] private static extern int mprotect(nint address, nuint size, int protection);
    [DllImport("libc")] private static extern int munmap(nint address, nuint size);
}
