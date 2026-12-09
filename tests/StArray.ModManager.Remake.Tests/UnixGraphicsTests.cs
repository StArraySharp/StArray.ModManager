using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StArray.ModManager.Backend.Common.Graphics.Vulkan;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;
using StArray.ModManager.Platforms.Posix;

namespace StArray.ModManager.Remake.Tests;

[NonParallelizable]
public sealed unsafe class UnixGraphicsTests
{
    private static Harness _active = null!;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PointerCallback(byte* value);

    [Test]
    public void SeamDispatcherPreservesUnsafeDelegateSignatureAndDisablesToOriginal()
    {
        nint replacement = NativeHookTestCode.AllocateByteReader();
        using var coordinator = new SeamCooperativeCoordinator();
        var factory = new SeamNativeHookFactory(coordinator);
        using var hook = factory.Create(replacement, new PointerCallback(value => *value + 100));
        hook.Enable();
        byte value = 5;
        Assert.That(((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value), Is.EqualTo(105));
        hook.Disable();
        Assert.That(((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value), Is.EqualTo(5));
        hook.Enable();
        Assert.That(((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value), Is.EqualTo(105));
        hook.Dispose();
        Assert.That(((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value), Is.EqualTo(5));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadByte(byte* value) => *value;

    [Test]
    public void SeamQuiesceDrainsOnlyBusinessCallbacksAndRejectsSelfDrain()
    {
        nint replacement = NativeHookTestCode.AllocateByteReader();
        using var coordinator = new SeamCooperativeCoordinator();
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        var factory = new SeamNativeHookFactory(coordinator);
        using var hook = factory.Create(replacement, new PointerCallback(value =>
        { entered.Set(); finish.Wait(TimeSpan.FromSeconds(10)); return *value + 100; }));
        hook.Enable();
        var invocation = Task.Run(() => { byte value = 5; return ((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value); });
        Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
        var drain = Task.Run(() => ((IQuiescentResource)hook).Quiesce());
        try
        {
            Assert.That(drain.Wait(TimeSpan.FromMilliseconds(100)), Is.False);
            byte value = 9;
            Assert.That(((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&value), Is.EqualTo(9), "New callbacks bypass the drained business owner.");
        }
        finally { finish.Set(); }
        Task.WaitAll(invocation, drain);
        Assert.That(invocation.Result, Is.EqualTo(105));
        Assert.Throws<InvalidOperationException>(hook.Enable, "Quiesce is terminal for the business owner.");

        INativeHook<PointerCallback>? self = null;
        Exception? selfDrain = null;
        replacement = NativeHookTestCode.AllocateByteReader();
        self = factory.Create(replacement, new PointerCallback(value =>
        {
            try { ((IQuiescentResource)self!).Quiesce(); }
            catch (Exception error) { selfDrain = error; }
            return *value;
        }));
        self.Enable();
        byte single = 7;
        ((delegate* unmanaged[Cdecl]<byte*, int>)replacement)(&single);
        Assert.That(selfDrain, Is.TypeOf<InvalidOperationException>());
        self.Dispose();
    }

    [Test]
    public void VulkanProcAddressCallsCaptureDeviceQueueAndSwapchain()
    {
        using var harness = new Harness();
        harness.Initialize();
        var swapchain = harness.Create(640, 480);
        Assert.That(harness.Hook.GetSwapchains(), Has.Count.EqualTo(1));
        var metadata = harness.Hook.GetSwapchains()[0];
        Assert.Multiple(() =>
        {
            Assert.That(metadata.Handle, Is.EqualTo(swapchain));
            Assert.That(metadata.Instance, Is.EqualTo((nint)1));
            Assert.That(metadata.PhysicalDevice, Is.EqualTo((nint)2));
            Assert.That(metadata.Device, Is.EqualTo((nint)3));
            Assert.That(metadata.Width, Is.EqualTo(640));
            Assert.That(metadata.Images, Is.EqualTo(new ulong[] { 100, 101 }));
            Assert.That(metadata.GraphicsQueueFamilies, Is.EqualTo(new uint[] { 0 }));
        });
        harness.Present([swapchain], [71, 72]);
        Assert.That(harness.PresentWaits, Is.EqualTo(new ulong[] { 71, 72 }), "No renderer means unchanged presentation.");
    }

    [Test]
    public void VulkanOverlayChainsSemaphoresAndPreservesSubmittedWaitsWhenNextRendererThrows()
    {
        var renderer = new RecordingRenderer { ThrowOnSecond = true };
        using var harness = new Harness(renderer);
        harness.Initialize();
        ulong first = harness.Create(640, 480), second = harness.Create(640, 480);
        harness.Present([first, second], [71, 72]);
        Assert.Multiple(() =>
        {
            Assert.That(renderer.Frames[0].WaitSemaphores, Is.EqualTo(new ulong[] { 71, 72 }));
            Assert.That(renderer.Frames[1].WaitSemaphores, Is.EqualTo(new ulong[] { 901 }));
            Assert.That(harness.PresentWaits, Is.EqualTo(new ulong[] { 901 }), "Application binary semaphores were already consumed.");
            Assert.That(harness.Errors, Has.Count.EqualTo(1));
            Assert.That(harness.PresentCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public void VulkanRecreationKeepsNewSwapchainAndReleasesOldAfterDeviceIdle()
    {
        var renderer = new RecordingRenderer();
        using var harness = new Harness(renderer);
        harness.Initialize();
        ulong old = harness.Create(640, 480), current = harness.Create(1280, 720, old);
        long oldGeneration = harness.Hook.GetSwapchains().Single(x => x.Handle == old).Generation;
        harness.Destroy(old);
        Assert.Multiple(() =>
        {
            Assert.That(renderer.Released, Is.EqualTo(new[] { old }));
            Assert.That(harness.Events, Is.EqualTo(new[] { "idle", "destroy:" + old }));
            Assert.That(harness.Hook.GetSwapchains(), Has.Count.EqualTo(1));
            Assert.That(harness.Hook.GetSwapchains()[0].Handle, Is.EqualTo(current));
            Assert.That(harness.Hook.GetSwapchains()[0].Generation, Is.GreaterThan(oldGeneration));
            Assert.That(harness.Hook.GetSwapchains()[0].Width, Is.EqualTo(1280));
        });
    }

    [Test]
    public void VulkanUnknownPresentExtensionsArePassedThroughAndDisposedCallbacksRemainCallable()
    {
        var renderer = new RecordingRenderer();
        using var harness = new Harness(renderer);
        harness.Initialize();
        ulong swapchain = harness.Create(100, 100);
        harness.Present([swapchain], [77], extension: 123);
        Assert.That(renderer.Frames, Is.Empty);
        Assert.That(harness.PresentWaits, Is.EqualTo(new ulong[] { 77 }));
        nint cached = harness.Proc("vkQueuePresentKHR", device: true);
        harness.Hook.Dispose();
        Assert.That(harness.Factory.DisposeCalls, Is.Zero, "Cached Vulkan delegates still require valid trampoline handles.");
        harness.Present([swapchain], [88], callback: cached);
        Assert.That(harness.PresentWaits, Is.EqualTo(new ulong[] { 88 }));
        Assert.That(renderer.Frames, Is.Empty);
    }

    [Test]
    public void VulkanNonDispatchableHandlesRemainIsolatedBetweenDevices()
    {
        using var harness = new Harness();
        harness.Initialize();
        ulong first = harness.Create(100, 100);
        harness.NextSwapchain = first - 1;
        ulong second = harness.Create(200, 200, device: 6);
        Assert.That(second, Is.EqualTo(first), "Vulkan non-dispatchable handles may repeat across devices.");
        Assert.That(harness.Hook.GetSwapchains(), Has.Count.EqualTo(2));
        harness.Destroy(first);
        Assert.That(harness.Hook.GetSwapchains(), Has.Count.EqualTo(1));
        Assert.That(harness.Hook.GetSwapchains()[0].Device, Is.EqualTo((nint)6));
    }

    [Test]
    public void VulkanDisposalRetainsFailedRendererMetadataForRetry()
    {
        var renderer = new RecordingRenderer { ReleaseFailures = 1 };
        using var harness = new Harness(renderer);
        harness.Initialize();
        ulong swapchain = harness.Create(300, 200);
        Assert.Throws<InvalidOperationException>(harness.Hook.Dispose);
        Assert.That(harness.Hook.GetSwapchains().Single().Handle, Is.EqualTo(swapchain));
        harness.Hook.Dispose();
        Assert.That(harness.Hook.GetSwapchains(), Is.Empty);
        Assert.That(renderer.Released, Is.EqualTo(new[] { swapchain }));
    }

    private sealed class RecordingRenderer : IVulkanOverlayRenderer
    {
        public bool ThrowOnSecond;
        public int ReleaseFailures;
        public readonly List<VulkanPresentFrame> Frames = new();
        public readonly List<ulong> Released = new();
        public bool TryRender(in VulkanPresentFrame frame, out ulong completionSemaphore)
        {
            Frames.Add(frame);
            if (ThrowOnSecond && Frames.Count == 2) throw new InvalidOperationException("Before submission.");
            completionSemaphore = 900 + (ulong)Frames.Count;
            return true;
        }
        public void Release(VulkanSwapchainInfo swapchain)
        {
            if (ReleaseFailures-- > 0) throw new InvalidOperationException("Temporary cleanup failure.");
            Released.Add(swapchain.Handle);
        }
    }

    private sealed class Harness : IDisposable
    {
        public readonly Dictionary<string, nint> Exports = new(StringComparer.Ordinal);
        public readonly FakeHooks Factory = new();
        public readonly List<Exception> Errors = new();
        public readonly List<string> Events = new();
        public ulong[] PresentWaits = [];
        public int PresentCalls;
        public ulong NextSwapchain = 20;
        public VulkanGraphicsHook Hook;

        public Harness(IVulkanOverlayRenderer? renderer = null)
        {
            _active = this;
            Exports.Add("vkGetInstanceProcAddr", (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint>)&GetProc);
            Exports.Add("vkGetDeviceProcAddr", (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint>)&GetDeviceProc);
            Exports.Add("vkCreateInstance", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint*, int>)&CreateInstance);
            Exports.Add("vkDestroyInstance", (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&DestroyInstance);
            Exports.Add("vkEnumeratePhysicalDevices", (nint)(delegate* unmanaged[Cdecl]<nint, uint*, nint*, int>)&EnumeratePhysical);
            Exports.Add("vkCreateDevice", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint*, int>)&CreateDevice);
            Exports.Add("vkDestroyDevice", (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&DestroyDevice);
            Exports.Add("vkGetDeviceQueue", (nint)(delegate* unmanaged[Cdecl]<nint, uint, uint, nint*, void>)&GetQueue);
            Exports.Add("vkGetPhysicalDeviceQueueFamilyProperties", (nint)(delegate* unmanaged[Cdecl]<nint, uint*, uint*, void>)&GetQueueProperties);
            Exports.Add("vkCreateSwapchainKHR", (nint)(delegate* unmanaged[Cdecl]<nint, CreateInfo*, nint, ulong*, int>)&CreateSwapchain);
            Exports.Add("vkDestroySwapchainKHR", (nint)(delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)&DestroySwapchain);
            Exports.Add("vkGetSwapchainImagesKHR", (nint)(delegate* unmanaged[Cdecl]<nint, ulong, uint*, ulong*, int>)&GetImages);
            Exports.Add("vkQueuePresentKHR", (nint)(delegate* unmanaged[Cdecl]<nint, PresentInfo*, int>)&QueuePresent);
            Exports.Add("vkDeviceWaitIdle", (nint)(delegate* unmanaged[Cdecl]<nint, int>)&DeviceIdle);
            Hook = new VulkanGraphicsHook(Factory, name => Exports.GetValueOrDefault(name), renderer, Errors.Add);
            Hook.Enable();
        }

        public nint Proc(string name, bool device = false)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* pointer = utf8)
            {
                string resolver = device ? "vkGetDeviceProcAddr" : "vkGetInstanceProcAddr";
                var get = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)Factory.Detour(Exports[resolver]);
                return get(device ? 3 : 1, pointer);
            }
        }

        public void Initialize()
        {
            nint instance, device, physical, queue;
            uint count = 1;
            ((delegate* unmanaged[Cdecl]<nint, uint*, nint*, int>)Proc("vkEnumeratePhysicalDevices"))(1, &count, &physical);
            ((delegate* unmanaged[Cdecl]<nint, nint, nint*, int>)Proc("vkCreateInstance"))(0, 0, &instance);
            ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint*, int>)Proc("vkCreateDevice"))(physical, 0, 0, &device);
            ((delegate* unmanaged[Cdecl]<nint, uint, uint, nint*, void>)Proc("vkGetDeviceQueue", true))(device, 0, 0, &queue);
        }

        public ulong Create(uint width, uint height, ulong old = 0, nint device = 3)
        {
            var info = new CreateInfo { Type = 1000001000, Surface = 5, MinImageCount = 2,
                Format = 44, Width = width, Height = height, Layers = 1, Usage = 0x10, Old = old };
            ulong swapchain;
            ((delegate* unmanaged[Cdecl]<nint, CreateInfo*, nint, ulong*, int>)Proc("vkCreateSwapchainKHR", true))(device, &info, 0, &swapchain);
            return swapchain;
        }

        public void Destroy(ulong swapchain) =>
            ((delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)Proc("vkDestroySwapchainKHR", true))(3, swapchain, 0);

        public void Present(ulong[] swapchains, ulong[] waits, nint extension = 0, nint callback = 0)
        {
            var indices = new uint[swapchains.Length];
            fixed (ulong* chains = swapchains)
            fixed (ulong* semaphores = waits)
            fixed (uint* images = indices)
            {
                var info = new PresentInfo { Type = 1000001001, Next = extension,
                    WaitCount = (uint)waits.Length, Waits = semaphores,
                    Count = (uint)swapchains.Length, Swapchains = chains, Images = images };
                ((delegate* unmanaged[Cdecl]<nint, PresentInfo*, int>)(callback == 0 ? Proc("vkQueuePresentKHR", true) : callback))(4, &info);
            }
        }

        public void Dispose() => Hook.Dispose();
    }

    private sealed class FakeHooks : INativeHookFactory
    {
        private readonly Dictionary<nint, Delegate> _detours = new();
        public int DisposeCalls;
        public INativeHook<T> Create<T>(nint target, T detour) where T : Delegate
        {
            _detours.Add(target, detour);
            return new FakeHook<T>(Marshal.GetDelegateForFunctionPointer<T>(target), () => DisposeCalls++);
        }
        public nint Detour(nint target) => Marshal.GetFunctionPointerForDelegate(_detours[target]);
    }

    private sealed class FakeHook<T>(T original, Action onDispose) : INativeHook<T> where T : Delegate
    {
        public T Original => original;
        public void Enable() { }
        public void Disable() { }
        public void Dispose() => onDispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct CreateInfo
    {
        public uint Type; public nint Next; public uint Flags; public ulong Surface;
        public uint MinImageCount, Format, ColorSpace, Width, Height, Layers, Usage, SharingMode, QueueFamilyCount;
        public uint* Families; public uint Transform, Alpha, PresentMode, Clipped; public ulong Old;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PresentInfo
    {
        public uint Type; public nint Next; public uint WaitCount; public ulong* Waits;
        public uint Count; public ulong* Swapchains; public uint* Images; public int* Results;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetProc(nint dispatch, byte* name) => _active.Exports.GetValueOrDefault(Marshal.PtrToStringUTF8((nint)name)!);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetDeviceProc(nint dispatch, byte* name) => _active.Exports.GetValueOrDefault(Marshal.PtrToStringUTF8((nint)name)!);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CreateInstance(nint info, nint allocator, nint* instance) { *instance = 1; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DestroyInstance(nint instance, nint allocator) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int EnumeratePhysical(nint instance, uint* count, nint* devices)
    { *count = 1; if (devices != null) devices[0] = 2; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CreateDevice(nint physical, nint info, nint allocator, nint* device) { *device = 3; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DestroyDevice(nint device, nint allocator) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void GetQueue(nint device, uint family, uint index, nint* queue) { *queue = 4; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void GetQueueProperties(nint physical, uint* count, uint* properties)
    { *count = 1; if (properties != null) { properties[0] = 1; properties[1] = 1; } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CreateSwapchain(nint device, CreateInfo* info, nint allocator, ulong* swapchain)
    { *swapchain = ++_active.NextSwapchain; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DestroySwapchain(nint device, ulong swapchain, nint allocator)
    { _active.Events.Add("destroy:" + swapchain); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetImages(nint device, ulong swapchain, uint* count, ulong* images)
    { *count = 2; if (images != null) { images[0] = 100; images[1] = 101; } return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int QueuePresent(nint queue, PresentInfo* info)
    { _active.PresentCalls++; _active.PresentWaits = new ReadOnlySpan<ulong>(info->Waits, (int)info->WaitCount).ToArray(); return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DeviceIdle(nint device) { _active.Events.Add("idle"); return 0; }
}
