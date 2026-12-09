using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Lifetimes;
using StArray.ModManager.Windows.Rendering;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.ImGui;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed unsafe class WindowsGraphicsTests
{
    [SetUp] public void WindowsOnly() { if (!OperatingSystem.IsWindows()) Assert.Ignore("Windows COM ABI fixture."); }

    [Test]
    public void ResizeReleasesBeforeNativeCallAndRebuildsOnNextFrame()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        long firstGeneration = sink.Frames.Single().Generation;
        Assert.That(factory.Resize(com.Chain, 1920, 1080), Is.Zero);
        factory.Present(com.Chain);
        Assert.That(com.Trace, Is.EqualTo(new[] { "render:640x480", "release", "native-resize", "render:1920x1080" }));
        Assert.That(sink.Frames[^1].Generation, Is.GreaterThan(firstGeneration));
        Assert.That(sink.Frames[^1].RenderTarget, Is.EqualTo(com.Chain));
    }

    [Test]
    public void FailedNativeResizeStillRebuildsAgainstOriginalBuffers()
    {
        using var com = new FakeCom { ResizeResult = unchecked((int)0x887A0001) };
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        Assert.That(factory.Resize(com.Chain, 100, 100), Is.EqualTo(com.ResizeResult));
        factory.Present(com.Chain);
        Assert.That(sink.Frames[^1].Width, Is.EqualTo(640));
        Assert.That(sink.Frames[^1].Generation, Is.GreaterThan(sink.Frames[0].Generation));
    }

    [Test]
    public void ReleaseFailurePreventsUnsafeResizeAndAllowsRetry()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace) { FailRelease = true };
        using var hook = new DirectXGraphicsHook(factory, sink);
        var faults = new List<Exception>();
        hook.Faulted += faults.Add;
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        Assert.That(factory.Resize(com.Chain, 800, 600), Is.EqualTo(unchecked((int)0x887A0001)));
        Assert.That(com.Trace, Does.Not.Contain("native-resize"));
        Assert.That(faults, Has.Count.EqualTo(1));
        sink.FailRelease = false;
        Assert.That(factory.Resize(com.Chain, 800, 600), Is.Zero);
        factory.Present(com.Chain);
        Assert.That(sink.Frames[^1].Width, Is.EqualTo(800));
    }

    [Test]
    public void PresentTestDoesNotRenderAndDeviceLossInvalidatesResources()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain, flags: 1);
        Assert.That(sink.Frames, Is.Empty);
        factory.Present(com.Chain);
        com.PresentResult = unchecked((int)0x887A0005);
        factory.Present(com.Chain);
        Assert.That(com.Trace[^1], Is.EqualTo("release"));
    }

    [Test]
    public void D3D12RendersOnlyWithItsExplicitDirectQueue()
    {
        using var com = new FakeCom(d3D12: true);
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        Assert.That(sink.Frames, Is.Empty);
        hook.BindCommandQueue(com.Chain, com.Queue);
        factory.Present(com.Chain);
        Assert.That(sink.Frames.Single().CommandQueue, Is.EqualTo(com.Queue));
        Assert.That(sink.Frames.Single().Surface.Api, Is.EqualTo(GraphicsApi.Direct3D12));
        Assert.That(sink.Frames.Single().Context, Is.EqualTo(nint.Zero));
    }

    [Test]
    public void ResizeBuffers1WithUnchangedCountChecksEveryQueueAndDropsInvalidBinding()
    {
        using var com = new FakeCom(d3D12: true);
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain, com.Queue);
        factory.Present(com.Chain);
        nint* queues = stackalloc nint[2] { com.Queue, 0 };
        factory.Resize1(com.Chain, 0, 800, 600, (nint)queues);
        factory.Present(com.Chain);
        Assert.That(sink.Frames, Has.Count.EqualTo(1), "An invalid changed queue array must not reuse the old queue.");
        queues[1] = com.Queue;
        factory.Resize1(com.Chain, 0, 800, 600, (nint)queues);
        factory.Present(com.Chain);
        Assert.That(sink.Frames, Has.Count.EqualTo(2));
    }

    [TestCase(false), TestCase(true)]
    public void Present1UsesLocalFullFrameDamageAfterOverlayAttempt(bool failDraw)
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        if (failDraw) sink.OnRender = () => throw new InvalidOperationException("Synthetic partial draw failure.");
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        WindowsNative.PresentParameters original = new() { DirtyRectsCount = 2, DirtyRects = 123, ScrollRect = 456, ScrollOffset = 789 };
        factory.Present1(com.Chain, 0, (nint)(&original));
        Assert.That(com.LastPresent1Pointer, Is.Not.EqualTo((nint)(&original)));
        Assert.That(com.LastPresent1.DirtyRectsCount, Is.Zero);
        Assert.That(com.LastPresent1.ScrollRect, Is.EqualTo(nint.Zero));
        Assert.That(com.LastPresent1.ScrollOffset, Is.EqualTo(nint.Zero));
        Assert.That(com.LastPresent1.DirtyRects, Is.EqualTo(nint.Zero));
        Assert.That(original.DirtyRectsCount, Is.EqualTo(2));
        Assert.That(original.DirtyRects, Is.EqualTo((nint)123));
        Assert.That(original.ScrollRect, Is.EqualTo((nint)456));
        Assert.That(original.ScrollOffset, Is.EqualTo((nint)789));
    }

    [TestCase(false), TestCase(true)]
    public void Present1PreservesHostDamageWhenNoOverlayIsAttempted(bool testPresent)
    {
        using var com = new FakeCom(d3D12: !testPresent);
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        WindowsNative.PresentParameters original = new() { DirtyRectsCount = 2, DirtyRects = 123, ScrollRect = 456, ScrollOffset = 789 };
        factory.Present1(com.Chain, testPresent ? 1u : 0u, (nint)(&original));
        Assert.That(sink.Frames, Is.Empty);
        Assert.That(com.LastPresent1Pointer, Is.EqualTo((nint)(&original)));
        Assert.That(com.LastPresent1.ScrollRect, Is.EqualTo((nint)456));
    }

    [Test]
    public void StopCanRetryAfterDisableFailureWithoutDroppingSink()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        factory.FailNextDisable = true;
        Assert.Throws<AggregateException>(hook.Dispose);
        Assert.That(com.Trace, Does.Not.Contain("release"));
        hook.Dispose();
        Assert.That(com.Trace.Count(x => x == "release"), Is.EqualTo(1));
    }

    [Test]
    public void FailedReleaseDuringSwapchainDestructionRetainsCleanupForDisposeRetry()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        factory.Present(com.Chain);
        sink.FailRelease = true;
        com.ReleaseRemaining = 0;
        Assert.That(factory.Release(com.Chain), Is.Zero);
        Assert.Throws<AggregateException>(hook.Dispose);
        sink.FailRelease = false;
        hook.Dispose();
        Assert.That(com.Trace.Count(x => x == "release"), Is.EqualTo(1));
    }

    [Test]
    public void NativeSeamDispatcherSupportsPointerDelegateAndDisable()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) Assert.Ignore("x64 instruction fixture.");
        var patchCoordinator = NativeHookTestCode.GraphicsCoordinator;
        nint code = VirtualAlloc(0, 4096, 0x3000, 0x40);
        if (code == 0) throw new InvalidOperationException("VirtualAlloc failed.");
        // int f(int* value) { return *value + 1; }, with room for Seam's 5-byte patch.
        Span<byte> bytes = new((void*)code, 32);
        bytes.Fill(0x90);
        new byte[] { 0x8b, 0x01, 0x83, 0xc0, 0x01, 0xc3 }.CopyTo(bytes);
        INativeHook<PointerDelegate>? installed = null;
        PointerDelegate callback = value => installed!.Original(value) + 10;
        using (installed = new SeamNativeHookFactory(patchCoordinator).Create(code, callback))
        {
            var call = (delegate* unmanaged[Stdcall]<int*, int>)code;
            int value = 4;
            Assert.That(call(&value), Is.EqualTo(5));
            installed.Enable();
            Assert.That(call(&value), Is.EqualTo(15));
            installed.Disable();
            Assert.That(call(&value), Is.EqualTo(5));
        }
        // The target and trampoline are deliberately process-lifetime allocations.
    }

    [Test]
    public void NativeHookQuiesceWaitsForInFlightDetourAndRejectsSelfWait()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) Assert.Ignore("x64 instruction fixture.");
        var patchCoordinator = NativeHookTestCode.GraphicsCoordinator;
        nint code = VirtualAlloc(0, 4096, 0x3000, 0x40);
        if (code == 0) throw new InvalidOperationException("VirtualAlloc failed.");
        Span<byte> bytes = new((void*)code, 32); bytes.Fill(0x90);
        new byte[] { 0x8b, 0x01, 0x83, 0xc0, 0x01, 0xc3 }.CopyTo(bytes);
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        INativeHook<PointerDelegate>? owner = null;
        Exception? selfError = null;
        PointerDelegate callback = value =>
        {
            try { ((IQuiescentResource)owner!).Quiesce(); }
            catch (Exception error) { selfError = error; }
            entered.Set();
            resume.Wait(TimeSpan.FromSeconds(5));
            return owner!.Original(value) + 10;
        };
        using (owner = new SeamNativeHookFactory(patchCoordinator).Create(code, callback))
        {
            owner.Enable();
            var invoking = Task.Run(() => { int value = 4; return ((delegate* unmanaged[Stdcall]<int*, int>)code)(&value); });
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            var quiescing = Task.Run(((IQuiescentResource)owner).Quiesce);
            try { Assert.That(quiescing.Wait(TimeSpan.FromMilliseconds(100)), Is.False); }
            finally { resume.Set(); }
            Assert.That(Task.WaitAll([invoking, quiescing], TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(invoking.Result, Is.EqualTo(15));
            Assert.That(selfError, Is.TypeOf<InvalidOperationException>());
            int finalValue = 4;
            Assert.That(((delegate* unmanaged[Stdcall]<int*, int>)code)(&finalValue), Is.EqualTo(5));
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int PointerDelegate(int* value);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protection);

    [Test]
    public void ResizeWaitsUntilRenderingLeavesTheSurface()
    {
        using var com = new FakeCom();
        var factory = new FakeHookFactory();
        var sink = new Sink(com.Trace);
        using var hook = new DirectXGraphicsHook(factory, sink);
        hook.AttachSwapChain(com.Chain);
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        sink.OnRender = () => { entered.Set(); Assert.That(resume.Wait(TimeSpan.FromSeconds(5)), Is.True); };
        var presenting = Task.Run(() => factory.Present(com.Chain));
        Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
        var resizing = Task.Run(() => factory.Resize(com.Chain, 800, 600));
        try { Assert.That(resizing.Wait(TimeSpan.FromMilliseconds(100)), Is.False); }
        finally { resume.Set(); }
        Assert.That(Task.WaitAll([presenting, resizing], TimeSpan.FromSeconds(5)), Is.True);
        Assert.That(com.Trace, Is.EqualTo(new[] { "render:640x480", "release", "native-resize" }));
    }

    [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
    public void NativeGraphicsResizeSmoke(bool d3D12, bool imGui)
    {
        var patchCoordinator = NativeHookTestCode.GraphicsCoordinator;
        var factory = new SeamNativeHookFactory(patchCoordinator);
        using var probe = new DirectXMethodProbe();
        int drawn = 0;
        using var frontend = imGui ? new ImGuiFrameSink(new ImGuiFrontendOptions
        {
            Draw = frame =>
            {
                Gui.Begin("DirectX resize smoke");
                Gui.TextUnformatted($"Real ImGui draw data at {frame.Width} x {frame.Height}");
                Gui.End();
                drawn++;
            }
        }) : null;
        using var sink = new NativeBufferSink(d3D12, frontend);
        using var hook = new DirectXGraphicsHook(factory, sink);
        List<Exception> faults = [];
        hook.Faulted += faults.Add;
        void Run(nint chain, nint queue)
        {
            hook.AttachSwapChain(chain, queue);
            var present = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)WindowsNative.Method(chain, 8);
            var resize = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)WindowsNative.Method(chain, 13);
            Assert.That(present(chain, 0, 0), Is.GreaterThanOrEqualTo(0));
            foreach (var (width, height) in new (uint, uint)[] { (800, 600), (1280, 720), (320, 240), (1920, 1080), (640, 480) })
            {
                Assert.That(resize(chain, 0, width, height, 0, 0), Is.Zero);
                Assert.That(present(chain, 0, 0), Is.GreaterThanOrEqualTo(0));
                Assert.That(sink.LastFrame.Width, Is.EqualTo((int)width));
                Assert.That(sink.LastFrame.Height, Is.EqualTo((int)height));
            }
            Assert.That(sink.RenderCount, Is.EqualTo(6));
            if (imGui) Assert.That(drawn, Is.EqualTo(6));
            Assert.That(faults, Is.Empty);
            TestContext.Out.WriteLine($"Native {(d3D12 ? "D3D12" : "D3D11")}: 6 presents and 5 resizes with real retained backbuffer references{(imGui ? " + ImGui GPU rendering" : "")} passed.");
        }
        if (d3D12)
        {
            nint chain = 0;
            probe.ProbeD3D12(value => chain = value, queue => Run(chain, queue));
        }
        else probe.ProbeD3D11(chain => Run(chain, 0));
    }

    private sealed class NativeBufferSink(bool d3D12, IGraphicsFrameSink? renderer) : IGraphicsFrameSink, IDisposable
    {
        private nint _buffer;
        internal GraphicsFrame LastFrame;
        internal int RenderCount;
        public void Render(in GraphicsFrame frame)
        {
            LastFrame = frame; RenderCount++;
            renderer?.Render(frame);
            if (_buffer != 0) return;
            var iid = new Guid(d3D12 ? "696442be-a72e-4059-bc79-5b5c98040fad" : "6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            nint buffer = 0;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)WindowsNative.Method(frame.Surface.Handle, 9))
                (frame.Surface.Handle, 0, &iid, &buffer));
            _buffer = buffer;
        }
        public void Release(GraphicsSurface surface) { renderer?.Release(surface); WindowsNative.Release(_buffer); _buffer = 0; }
        public void Dispose() => Release(LastFrame.Surface);
    }

    private sealed class Sink(List<string> trace) : IGraphicsFrameSink
    {
        public readonly List<GraphicsFrame> Frames = [];
        public bool FailRelease;
        public Action? OnRender;
        public void Render(in GraphicsFrame frame)
        {
            trace.Add($"render:{frame.Width}x{frame.Height}");
            Frames.Add(frame);
            OnRender?.Invoke();
        }
        public void Release(GraphicsSurface surface)
        {
            if (FailRelease) throw new TimeoutException("Synthetic GPU fence timeout.");
            trace.Add("release");
        }
    }

    private sealed class FakeHookFactory : INativeHookFactory
    {
        private readonly Dictionary<nint, Delegate> _detours = [];
        internal bool FailNextDisable;
        public INativeHook<T> Create<T>(nint target, T detour) where T : Delegate
        {
            _detours.Add(target, detour);
            return new FakeHook<T>(Marshal.GetDelegateForFunctionPointer<T>(target),
                () => { if (FailNextDisable) { FailNextDisable = false; throw new InvalidOperationException("Synthetic disable failure."); } },
                () => _detours.Remove(target));
        }
        public int Present(nint chain, uint flags = 0) => ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)
            Marshal.GetFunctionPointerForDelegate(_detours[FakeCom.PresentAddress]))(chain, 0, flags);
        public int Resize(nint chain, uint width, uint height) => ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)
            Marshal.GetFunctionPointerForDelegate(_detours[FakeCom.ResizeAddress]))(chain, 0, width, height, 0, 0);
        public int Resize1(nint chain, uint count, uint width, uint height, nint queues) => ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, nint, nint, int>)
            Marshal.GetFunctionPointerForDelegate(_detours[FakeCom.Resize1Address]))(chain, count, width, height, 0, 0, 0, queues);
        public int Present1(nint chain, uint flags, nint parameters) => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint, int>)
            Marshal.GetFunctionPointerForDelegate(_detours[FakeCom.Present1Address]))(chain, 0, flags, parameters);
        public uint Release(nint chain) => ((delegate* unmanaged[Stdcall]<nint, uint>)
            Marshal.GetFunctionPointerForDelegate(_detours[FakeCom.ReleaseAddress]))(chain);
        private sealed class FakeHook<T>(T original, Action disable, Action dispose) : INativeHook<T> where T : Delegate
        {
            public T Original => original;
            public void Enable() { }
            public void Disable() => disable();
            public void Dispose() => dispose();
        }
    }

    private sealed class FakeCom : IDisposable
    {
        private static readonly Guid D3D11 = new("db6f6ddb-ac77-4e88-8253-819df9bbf140");
        private static readonly Guid D3D12 = new("189819f1-1db6-4b57-be54-1821339b85f7");
        private static readonly Guid QueueId = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
        private static readonly Guid Chain3Id = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
        private static readonly Guid Chain1Id = new("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
        private static readonly ConcurrentDictionary<nint, FakeCom> Owners = new();
        private readonly List<nint> _allocations = [];
        private readonly bool _d3D12;
        internal readonly nint Chain, Device, Context, Queue;
        internal readonly List<string> Trace = [];
        internal int ResizeResult, PresentResult;
        internal uint ReleaseRemaining = 1;
        internal nint LastPresent1Pointer;
        internal WindowsNative.PresentParameters LastPresent1;
        private uint _width = 640, _height = 480;
        internal static nint PresentAddress => (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, int>)&NativePresent;
        internal static nint ResizeAddress => (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)&NativeResize;
        internal static nint Resize1Address => (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, nint, nint, int>)&NativeResize1;
        internal static nint Present1Address => (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, nint, int>)&NativePresent1;
        internal static nint ReleaseAddress => (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release;

        internal FakeCom(bool d3D12 = false)
        {
            _d3D12 = d3D12;
            Chain = Allocate(); Device = Allocate(); Context = Allocate(); Queue = Allocate();
            Table(Chain)[7] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&GetDevice;
            Table(Chain)[8] = PresentAddress;
            Table(Chain)[12] = (nint)(delegate* unmanaged[Stdcall]<nint, Description*, int>)&GetDescription;
            Table(Chain)[13] = ResizeAddress;
            Table(Chain)[39] = Resize1Address;
            Table(Chain)[22] = Present1Address;
            Table(Device)[40] = (nint)(delegate* unmanaged[Stdcall]<nint, nint*, void>)&GetContext;
            Table(Queue)[7] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&GetDevice;
            Table(Queue)[10] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, void>)&Execute;
            Table(Queue)[18] = (nint)(delegate* unmanaged[Stdcall]<nint, QueueDescription*, QueueDescription*>)&GetQueueDescription;
        }

        private nint Allocate()
        {
            var table = (nint)NativeMemory.AllocZeroed(64, (nuint)sizeof(nint));
            var instance = (nint)NativeMemory.Alloc((nuint)sizeof(nint));
            *(nint*)instance = table;
            _allocations.Add(table); _allocations.Add(instance); Owners[instance] = this;
            Table(instance)[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&Query;
            Table(instance)[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef;
            Table(instance)[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release;
            return instance;
        }
        private static nint* Table(nint instance) => *(nint**)instance;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Query(nint self, Guid* iid, nint* result)
        {
            var owner = Owners[self];
            if (self == owner.Queue && *iid == QueueId) { *result = self; return 0; }
            if (self == owner.Chain && (*iid == Chain3Id || *iid == Chain1Id)) { *result = self; return 0; }
            *result = 0; return unchecked((int)0x80004002);
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint AddRef(nint self) => 2;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint Release(nint self) => Owners[self].ReleaseRemaining;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetDevice(nint self, Guid* iid, nint* result)
        {
            var owner = Owners[self];
            if (*iid == (owner._d3D12 ? D3D12 : D3D11)) { *result = owner.Device; return 0; }
            *result = 0; return unchecked((int)0x80004002);
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static void GetContext(nint self, nint* context) => *context = Owners[self].Context;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetDescription(nint self, Description* result)
        {
            var owner = Owners[self]; *result = new() { Count = 2, Mode = new() { Width = owner._width, Height = owner._height } }; return 0;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int NativePresent(nint self, uint sync, uint flags) => Owners[self].PresentResult;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int NativePresent1(nint self, uint sync, uint flags, nint parameters)
        {
            var owner = Owners[self];
            owner.LastPresent1Pointer = parameters;
            owner.LastPresent1 = parameters == 0 ? default : *(WindowsNative.PresentParameters*)parameters;
            return owner.PresentResult;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int NativeResize(nint self, uint count, uint width, uint height, uint format, uint flags)
            => ResizeCore(self, width, height);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int NativeResize1(nint self, uint count, uint width, uint height, uint format, uint flags, nint masks, nint queues)
            => ResizeCore(self, width, height);
        private static int ResizeCore(nint self, uint width, uint height)
        {
            var owner = Owners[self]; owner.Trace.Add("native-resize");
            if (owner.ResizeResult >= 0) { owner._width = width; owner._height = height; }
            return owner.ResizeResult;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void Execute(nint self, uint count, nint lists) { }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static QueueDescription* GetQueueDescription(nint self, QueueDescription* result)
        { *result = default; return result; }
        [StructLayout(LayoutKind.Sequential)] private struct QueueDescription { public int Type, Priority; public uint Flags, NodeMask; }
        [StructLayout(LayoutKind.Sequential)] private struct Mode { public uint Width, Height, RateNumerator, RateDenominator, Format, Scanline, Scaling; }
        [StructLayout(LayoutKind.Sequential)] private struct Description
        {
            public Mode Mode;
            public uint SampleCount, SampleQuality, Usage, Count;
            public nint Window;
            public int Windowed;
            public uint Effect, Flags;
        }
        public void Dispose()
        {
            Owners.TryRemove(Chain, out _); Owners.TryRemove(Device, out _);
            Owners.TryRemove(Context, out _); Owners.TryRemove(Queue, out _);
            foreach (var allocation in _allocations) NativeMemory.Free((void*)allocation);
        }
    }
}
