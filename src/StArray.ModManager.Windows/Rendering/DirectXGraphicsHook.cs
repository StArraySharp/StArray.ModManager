using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Windows.Rendering;

[Flags]
public enum DirectXHookApis { Direct3D11 = 1, Direct3D12 = 2 }

/// <summary>C# DXGI interception shared by D3D11 and D3D12; it never resizes an application's buffers itself.</summary>
/// <remarks>
/// The sink owns its render targets, allocators, command lists and fences. It must synchronously release
/// all swap-chain-buffer references in Release and, for D3D12, wait for its own submissions first.
/// RenderTarget and Surface.Handle contain IDXGISwapChain*, not an RTV. Pointers are borrowed for the call.
/// </remarks>
public sealed unsafe class DirectXGraphicsHook : IDisposable, IQuiescentResource
{
    private readonly INativeHookFactory _factory;
    private IGraphicsFrameSink? _sink;
    private readonly HookLifetime _lifetime = new();
    private readonly Dictionary<nint, SurfaceState> _surfaces = [];
    private readonly object _surfaceGate = new();
    private readonly object _disposeGate = new();
    private bool _installed, _disposed;

    public event Action<Exception>? Faulted;
    /// <summary>Observed native command submission, before the original call. All pointers are borrowed.</summary>
    public event Action<nint, uint, nint>? CommandListsExecuting;

    public DirectXGraphicsHook(INativeHookFactory factory, IGraphicsFrameSink sink)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    /// <summary>Probes temporary devices to discover native method addresses, then enables all hooks.</summary>
    /// <remarks>Call outside DllMain/loader lock. Does not create an ImGui context or visible application window.</remarks>
    public void Install(DirectXHookApis apis = DirectXHookApis.Direct3D11 | DirectXHookApis.Direct3D12)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_installed) return;
        if (apis == 0 || (apis & ~(DirectXHookApis.Direct3D11 | DirectXHookApis.Direct3D12)) != 0)
            throw new ArgumentOutOfRangeException(nameof(apis));
        try
        {
            using var probe = new DirectXMethodProbe();
            if ((apis & DirectXHookApis.Direct3D11) != 0) probe.ProbeD3D11(HookSwapChain);
            if ((apis & DirectXHookApis.Direct3D12) != 0) probe.ProbeD3D12(HookSwapChain, HookQueue);
            DirectXMethodProbe.ProbeFactory(HookFactory);
            _lifetime.Enable();
            _installed = true;
        }
        catch (Exception installation)
        {
            try { Dispose(); }
            catch (Exception cleanup)
            {
                throw new AggregateException("DirectX hook installation and cleanup failed; retain the driver and retry disposal.", installation, cleanup);
            }
            throw;
        }
    }

    /// <summary>Attach custom/previously created swap chains whose implementation differs from the probe.</summary>
    public void AttachSwapChain(nint swapChain, nint directCommandQueue = 0)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (swapChain == 0) throw new ArgumentException("Swap chain cannot be null.", nameof(swapChain));
        HookSwapChain(swapChain);
        if (directCommandQueue != 0) BindCommandQueue(swapChain, directCommandQueue);
        _lifetime.Enable();
        _installed = true;
    }

    /// <summary>Explicit association for existing D3D12 chains. Never guesses a queue from global submissions.</summary>
    public void BindCommandQueue(nint swapChain, nint directCommandQueue)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (swapChain == 0 || directCommandQueue == 0) throw new ArgumentException("Swap chain and queue must be nonzero.");
        Marshal.ThrowExceptionForHR(WindowsNative.QueryInterface(directCommandQueue, WindowsNative.IidD3D12CommandQueue, out var queue));
        try
        {
            WindowsNative.CommandQueueDescription description;
            // MSVC COM returns 16-byte structs through a hidden buffer after `this`, unlike
            // an ordinary C ABI struct return. Keep this identical to Silk.NET's GetDesc fixup.
            ((delegate* unmanaged[Stdcall]<nint, WindowsNative.CommandQueueDescription*, WindowsNative.CommandQueueDescription*>)
                WindowsNative.Method(queue, 18))(queue, &description);
            if (description.Type != 0) throw new ArgumentException("Only a D3D12 DIRECT queue can render an overlay.", nameof(directCommandQueue));
            Marshal.ThrowExceptionForHR(WindowsNative.GetDevice(swapChain, WindowsNative.IidD3D12Device, out var swapDevice));
            try
            {
                Marshal.ThrowExceptionForHR(WindowsNative.GetDevice(queue, WindowsNative.IidD3D12Device, out var queueDevice));
                try
                {
                    if (swapDevice != queueDevice) throw new ArgumentException("Swap chain and queue belong to different D3D12 devices.");
                }
                finally { WindowsNative.Release(queueDevice); }
            }
            finally { WindowsNative.Release(swapDevice); }
            HookQueue(queue);
            var state = GetState(swapChain);
            lock (state)
            {
                if (state.Queue == queue) return;
                ReleaseRenderer(state, swapChain);
                WindowsNative.AddRef(queue);
                var old = state.Queue;
                state.Queue = queue;
                WindowsNative.Release(old);
            }
            if (_installed) _lifetime.Enable();
        }
        finally { WindowsNative.Release(queue); }
    }

    private SurfaceState GetState(nint swapChain)
    {
        lock (_surfaceGate)
        {
            if (!_surfaces.TryGetValue(swapChain, out var state)) _surfaces.Add(swapChain, state = new());
            return state;
        }
    }

    private void HookSwapChain(nint swapChain)
    {
        INativeHook<PresentDelegate>? present = null;
        present = _lifetime.Add(_factory, WindowsNative.Method(swapChain, 8), new PresentDelegate((chain, sync, flags) =>
            Present(present!, chain, sync, flags)));
        INativeHook<ResizeDelegate>? resize = null;
        resize = _lifetime.Add(_factory, WindowsNative.Method(swapChain, 13), new ResizeDelegate((chain, count, width, height, format, flags) =>
            Resize(resize!, chain, count, width, height, format, flags)));
        INativeHook<ReleaseDelegate>? release = null;
        release = _lifetime.Add(_factory, WindowsNative.Method(swapChain, 2), new ReleaseDelegate(chain => Release(release!, chain)));

        if (WindowsNative.QueryInterface(swapChain, WindowsNative.IidSwapChain1, out var chain1) >= 0)
        {
            try
            {
                INativeHook<Present1Delegate>? present1 = null;
                present1 = _lifetime.Add(_factory, WindowsNative.Method(chain1, 22), new Present1Delegate((chain, sync, flags, parameters) =>
                    Present1(present1!, chain, sync, flags, parameters)));
            }
            finally { WindowsNative.Release(chain1); }
        }
        if (WindowsNative.QueryInterface(swapChain, WindowsNative.IidSwapChain3, out var chain3) >= 0)
        {
            try
            {
                INativeHook<Resize1Delegate>? resize1 = null;
                resize1 = _lifetime.Add(_factory, WindowsNative.Method(chain3, 39), new Resize1Delegate((chain, count, width, height, format, flags, masks, queues) =>
                    Resize1(resize1!, chain, count, width, height, format, flags, masks, queues)));
            }
            finally { WindowsNative.Release(chain3); }
        }
    }

    private void HookQueue(nint queue)
    {
        INativeHook<ExecuteDelegate>? execute = null;
        execute = _lifetime.Add(_factory, WindowsNative.Method(queue, 10), new ExecuteDelegate((target, count, lists) =>
        {
            _lifetime.Enter(out bool notify);
            try
            {
                if (notify) try { CommandListsExecuting?.Invoke(target, count, lists); } catch (Exception error) { Report(error); }
                execute!.Original(target, count, lists);
            }
            finally { _lifetime.Exit(notify); }
        }));
    }

    private void HookFactory(nint factory)
    {
        INativeHook<CreateSwapChainDelegate>? create = null;
        create = _lifetime.Add(_factory, WindowsNative.Method(factory, 10), new CreateSwapChainDelegate((self, device, description, output) =>
        {
            _lifetime.Enter(out bool capture);
            try
            {
                int result = create!.Original(self, device, description, output);
                if (capture && result >= 0 && output != 0) CaptureQueue(*(nint*)output, device);
                return result;
            }
            finally { _lifetime.Exit(capture); }
        }));
        if (WindowsNative.QueryInterface(factory, WindowsNative.IidFactory2, out var factory2) < 0) return;
        try
        {
            INativeHook<CreateForHwndDelegate>? hwnd = null;
            hwnd = _lifetime.Add(_factory, WindowsNative.Method(factory2, 15), new CreateForHwndDelegate((self, device, window, description, fullScreen, restrictOutput, output) =>
            {
                _lifetime.Enter(out bool capture);
                try
                {
                    int result = hwnd!.Original(self, device, window, description, fullScreen, restrictOutput, output);
                    if (capture && result >= 0 && output != 0) CaptureQueue(*(nint*)output, device);
                    return result;
                }
                finally { _lifetime.Exit(capture); }
            }));
            INativeHook<CreateForCoreWindowDelegate>? core = null;
            core = _lifetime.Add(_factory, WindowsNative.Method(factory2, 16), new CreateForCoreWindowDelegate((self, device, window, description, restrictOutput, output) =>
            {
                _lifetime.Enter(out bool capture);
                try
                {
                    int result = core!.Original(self, device, window, description, restrictOutput, output);
                    if (capture && result >= 0 && output != 0) CaptureQueue(*(nint*)output, device);
                    return result;
                }
                finally { _lifetime.Exit(capture); }
            }));
            INativeHook<CreateCompositionDelegate>? composition = null;
            composition = _lifetime.Add(_factory, WindowsNative.Method(factory2, 24), new CreateCompositionDelegate((self, device, description, restrictOutput, output) =>
            {
                _lifetime.Enter(out bool capture);
                try
                {
                    int result = composition!.Original(self, device, description, restrictOutput, output);
                    if (capture && result >= 0 && output != 0) CaptureQueue(*(nint*)output, device);
                    return result;
                }
                finally { _lifetime.Exit(capture); }
            }));
        }
        finally { WindowsNative.Release(factory2); }
    }

    private void CaptureQueue(nint swapChain, nint deviceOrQueue)
    {
        try
        {
            HookSwapChain(swapChain);
            if (WindowsNative.QueryInterface(deviceOrQueue, WindowsNative.IidD3D12CommandQueue, out var queue) >= 0)
            {
                try { BindCommandQueue(swapChain, queue); }
                finally { WindowsNative.Release(queue); }
            }
            _lifetime.Enable();
        }
        catch (Exception error) { Report(error); }
    }

    private int Present(INativeHook<PresentDelegate> hook, nint chain, uint sync, uint flags)
    {
        _lifetime.Enter(out bool render);
        try
        {
            if (!render) return hook.Original(chain, sync, flags);
            var state = GetState(chain);
            lock (state)
            {
                if ((flags & WindowsNative.DxgiPresentTest) == 0) TryRender(state, chain);
                int result = hook.Original(chain, sync, flags);
                if (result is WindowsNative.DeviceRemoved or WindowsNative.DeviceReset) TryRelease(state, chain);
                return result;
            }
        }
        finally { _lifetime.Exit(render); }
    }

    private int Present1(INativeHook<Present1Delegate> hook, nint chain, uint sync, uint flags, nint parameters)
    {
        _lifetime.Enter(out bool render);
        try
        {
            if (!render) return hook.Original(chain, sync, flags, parameters);
            var state = GetState(chain);
            lock (state)
            {
                bool overlayAttempted = (flags & WindowsNative.DxgiPresentTest) == 0 && TryRender(state, chain);
                // The application's dirty/scroll rectangles do not include overlay pixels. A
                // local zeroed parameters block asks DXGI to update the complete frame, without
                // mutating the application's memory or replaying its scroll over the overlay.
                WindowsNative.PresentParameters fullFrame = default;
                int result = hook.Original(chain, sync, flags, overlayAttempted ? (nint)(&fullFrame) : parameters);
                if (result is WindowsNative.DeviceRemoved or WindowsNative.DeviceReset) TryRelease(state, chain);
                return result;
            }
        }
        finally { _lifetime.Exit(render); }
    }

    private int Resize(INativeHook<ResizeDelegate> hook, nint chain, uint count, uint width, uint height, uint format, uint flags)
    {
        _lifetime.Enter(out bool resize);
        try
        {
            if (!resize) return hook.Original(chain, count, width, height, format, flags);
            var state = GetState(chain);
            lock (state)
            {
                if (!TryRelease(state, chain)) return WindowsNative.InvalidCall;
                // The original call is safe only after every overlay reference has retired.
                return hook.Original(chain, count, width, height, format, flags);
            }
        }
        finally { _lifetime.Exit(resize); }
    }

    private int Resize1(INativeHook<Resize1Delegate> hook, nint chain, uint count, uint width, uint height, uint format, uint flags, nint masks, nint queues)
    {
        _lifetime.Enter(out bool resize);
        try
        {
            if (!resize) return hook.Original(chain, count, width, height, format, flags, masks, queues);
            var state = GetState(chain);
            lock (state)
            {
                if (!TryRelease(state, chain)) return WindowsNative.InvalidCall;
                int result = hook.Original(chain, count, width, height, format, flags, masks, queues);
                // ResizeBuffers1 may change the presenting queue. Queue 0 is valid only after success,
                // and only a single consistent direct queue is supported by this renderer contract.
                if (result >= 0 && queues != 0)
                {
                    uint queueCount = count;
                    if (queueCount == 0 && WindowsNative.GetSwapChainDescription(chain, out var currentDescription) >= 0)
                        queueCount = currentDescription.BufferCount;
                    var queueArray = (nint*)queues;
                    bool same = queueCount != 0;
                    for (uint i = 1; i < queueCount; i++) same &= queueArray[i] == queueArray[0];
                    try
                    {
                        if (!same || queueArray[0] == 0)
                            throw new NotSupportedException("A swap chain using different presenting queues requires an explicit per-buffer queue adapter.");
                        BindCommandQueue(chain, queueArray[0]);
                    }
                    catch (Exception error)
                    {
                        // The original resize succeeded, so retaining the old queue would be wrong.
                        WindowsNative.Release(state.Queue); state.Queue = 0;
                        Report(error);
                    }
                }
                return result;
            }
        }
        finally { _lifetime.Exit(resize); }
    }

    private uint Release(INativeHook<ReleaseDelegate> hook, nint chain)
    {
        _lifetime.Enter(out bool cleanup);
        try
        {
            uint remaining = hook.Original(chain);
            if (cleanup && remaining == 0)
            {
                SurfaceState? state;
                lock (_surfaceGate) _surfaces.TryGetValue(chain, out state);
                if (state is not null)
                    lock (state)
                    {
                        // A GPU wait can fail even during destruction. Retain ownership so an
                        // external Dispose can retry instead of losing the sink/queue cleanup.
                        if (TryRelease(state, chain))
                        {
                            WindowsNative.Release(state.Queue); state.Queue = 0;
                            lock (_surfaceGate)
                                if (_surfaces.TryGetValue(chain, out var current) && ReferenceEquals(current, state))
                                    _surfaces.Remove(chain);
                        }
                    }
            }
            return remaining;
        }
        finally { _lifetime.Exit(cleanup); }
    }

    private bool TryRender(SurfaceState state, nint chain)
    {
        nint device = 0, context = 0;
        bool attempted = false;
        try
        {
            GraphicsApi api;
            if (WindowsNative.GetDevice(chain, WindowsNative.IidD3D11Device, out device) >= 0)
            {
                api = GraphicsApi.Direct3D11;
                context = WindowsNative.GetImmediateContext(device);
            }
            else if (WindowsNative.GetDevice(chain, WindowsNative.IidD3D12Device, out device) >= 0)
            {
                api = GraphicsApi.Direct3D12;
                if (state.Queue == 0) return false; // Wait for a genuine swap-chain/queue association.
            }
            else return false;
            if (WindowsNative.GetSwapChainDescription(chain, out var description) < 0) return false;
            int width = checked((int)description.BufferDescription.Width), height = checked((int)description.BufferDescription.Height);
            if (width <= 0 || height <= 0) return false;
            if (state.Api != api || state.Device != device || state.Width != width || state.Height != height)
            {
                ReleaseRenderer(state, chain);
                state.Api = api; state.Device = device; state.Width = width; state.Height = height;
            }
            state.HasRenderer = true;
            attempted = true;
            _sink!.Render(new GraphicsFrame(new(api, chain), device, context, chain, state.Queue, width, height, state.Generation));
        }
        catch (Exception error)
        {
            Report(error);
            TryRelease(state, chain);
        }
        finally { WindowsNative.Release(context); WindowsNative.Release(device); }
        return attempted; // A failing renderer may already have modified pixels or submitted GPU work.
    }

    private void ReleaseRenderer(SurfaceState state, nint chain)
    {
        if (state.HasRenderer) _sink!.Release(new(state.Api, chain));
        state.HasRenderer = false;
        state.Generation++;
    }
    private bool TryRelease(SurfaceState state, nint chain)
    {
        try { ReleaseRenderer(state, chain); return true; }
        catch (Exception error) { Report(error); return false; }
    }
    private void Report(Exception error) { try { Faulted?.Invoke(error); } catch { /* Native ABI boundary. */ } }

    public void Dispose()
    {
        lock (_disposeGate)
        {
            if (_disposed) return;
            _lifetime.StopAndDrain();
            lock (_surfaceGate)
            {
                List<Exception> failures = [];
                foreach (var (chain, state) in _surfaces.ToArray())
                    lock (state)
                    {
                        try { ReleaseRenderer(state, chain); }
                        catch (Exception error) { failures.Add(error); Report(error); continue; }
                        WindowsNative.Release(state.Queue); state.Queue = 0;
                        _surfaces.Remove(chain);
                    }
                if (failures.Count != 0) throw new AggregateException("Graphics resources could not be retired; disposal can be retried.", failures);
            }
            _sink = null;
            Faulted = null;
            CommandListsExecuting = null;
            _disposed = true;
        }
    }

    /// <summary>Stops and drains frame callbacks without releasing frontend GPU resources yet.</summary>
    public void Quiesce() => _lifetime.StopAndDrain();

    private sealed class SurfaceState
    {
        internal GraphicsApi Api;
        internal nint Device, Queue;
        internal int Width, Height;
        internal long Generation;
        internal bool HasRenderer;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int PresentDelegate(nint chain, uint sync, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Present1Delegate(nint chain, uint sync, uint flags, nint parameters);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ResizeDelegate(nint chain, uint count, uint width, uint height, uint format, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Resize1Delegate(nint chain, uint count, uint width, uint height, uint format, uint flags, nint nodeMasks, nint queues);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint ReleaseDelegate(nint instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ExecuteDelegate(nint queue, uint count, nint commandLists);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateSwapChainDelegate(nint factory, nint device, nint description, nint output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateForHwndDelegate(nint factory, nint device, nint window, nint description, nint fullscreen, nint restrictOutput, nint output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateForCoreWindowDelegate(nint factory, nint device, nint window, nint description, nint restrictOutput, nint output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateCompositionDelegate(nint factory, nint device, nint description, nint restrictOutput, nint output);
}
