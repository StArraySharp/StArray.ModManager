using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Windows.Rendering;

/// <summary>Calls an optional frontend in the application's current WGL context immediately before swapping.</summary>
public sealed class WglGraphicsHook : IDisposable, IQuiescentResource
{
    /// <summary>Resolve OpenGL entry points for the current WGL context; call only on its render thread.</summary>
    public static nint GetProcAddress(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var address = WindowsNative.wglGetProcAddress(name);
        if (address is not (0 or 1 or 2 or 3 or -1)) return address;
        var module = WindowsNative.GetModuleHandleW("opengl32.dll");
        return module == 0 ? 0 : WindowsNative.GetProcAddress(module, name);
    }

    private readonly INativeHookFactory _factory;
    private IGraphicsFrameSink? _sink;
    private readonly HookLifetime _lifetime = new();
    private readonly Dictionary<nint, SurfaceState> _surfaces = [];
    private readonly object _surfaceGate = new();
    private readonly object _disposeGate = new();
    private bool _installed;
    private bool _disposed;
    public event Action<Exception>? Faulted;

    public WglGraphicsHook(INativeHookFactory factory, IGraphicsFrameSink sink)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public void Install()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_installed) return;
        var exports = new List<nint>();
        foreach (var (moduleName, export) in new[] { ("gdi32.dll", "SwapBuffers"), ("opengl32.dll", "wglSwapBuffers") })
        {
            var module = NativeLibrary.Load(moduleName);
            if (NativeLibrary.TryGetExport(module, export, out var target) && !exports.Contains(target)) exports.Add(target);
            // System graphics modules must stay loaded for the hook's lifetime.
        }
        if (exports.Count == 0) throw new EntryPointNotFoundException("No WGL swap function was found.");
        try
        {
            foreach (var target in exports)
            {
                INativeHook<SwapDelegate>? hook = null;
                hook = _lifetime.Add(_factory, target, new SwapDelegate(dc => Swap(hook!, dc)));
            }
            var openGl = NativeLibrary.Load("opengl32.dll");
            INativeHook<MakeCurrentDelegate>? makeCurrent = null;
            makeCurrent = _lifetime.Add(_factory, NativeLibrary.GetExport(openGl, "wglMakeCurrent"),
                new MakeCurrentDelegate((dc, context) =>
                {
                    _lifetime.Enter(out bool release);
                    try
                    {
                        if (release && WindowsNative.wglGetCurrentContext() is var old && old != 0 && old != context)
                            try { ReleaseCurrentContext(); } catch (Exception error) { Report(error); }
                        return makeCurrent!.Original(dc, context);
                    }
                    finally { _lifetime.Exit(release); }
                }));
            INativeHook<DeleteContextDelegate>? deleteContext = null;
            deleteContext = _lifetime.Add(_factory, NativeLibrary.GetExport(openGl, "wglDeleteContext"),
                new DeleteContextDelegate(context =>
                {
                    _lifetime.Enter(out bool release);
                    try
                    {
                        if (release && WindowsNative.wglGetCurrentContext() == context)
                            try { ReleaseCurrentContext(); } catch (Exception error) { Report(error); }
                        return deleteContext!.Original(context);
                    }
                    finally { _lifetime.Exit(release); }
                }));
            _lifetime.Enable();
            _installed = true;
        }
        catch (Exception installation)
        {
            try { Dispose(); }
            catch (Exception cleanup)
            {
                throw new AggregateException("WGL hook installation and cleanup failed; retain the driver and retry disposal.", installation, cleanup);
            }
            throw;
        }
    }

    private int Swap(INativeHook<SwapDelegate> hook, nint dc)
    {
        _lifetime.Enter(out bool render);
        try
        {
            if (render)
            {
                try { Render(dc); }
                catch (Exception error) { Report(error); }
            }
            return hook.Original(dc);
        }
        finally { _lifetime.Exit(render); }
    }

    private void Render(nint dc)
    {
        var context = WindowsNative.wglGetCurrentContext();
        var window = WindowsNative.WindowFromDC(dc);
        if (context == 0 || window == 0 || !WindowsNative.GetClientRect(window, out var bounds)) return;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0) return; // Minimized/destroyed targets are not renderable.
        SurfaceState state;
        lock (_surfaceGate)
        {
            if (!_surfaces.TryGetValue(context, out state!)) _surfaces.Add(context, state = new());
        }
        lock (state)
        {
            var surface = new GraphicsSurface(GraphicsApi.OpenGL, context);
            if (state.Context != context || state.Width != width || state.Height != height)
            {
                if (state.HasRenderer) _sink!.Release(surface);
                state.HasRenderer = false;
                state.Context = context; state.Width = width; state.Height = height; state.Generation++;
            }
            state.HasRenderer = true;
            _sink!.Render(new GraphicsFrame(surface, dc, context, 0, 0, width, height, state.Generation));
        }
    }

    /// <summary>Release before host-specific context switching/deletion (for example wglMakeContextCurrentARB).</summary>
    public void ReleaseCurrentContext()
    {
        var context = WindowsNative.wglGetCurrentContext();
        if (context == 0) return;
        lock (_surfaceGate)
            foreach (var (handle, state) in _surfaces)
                lock (state)
                    if (state.HasRenderer && state.Context == context)
                    {
                        _sink!.Release(new(GraphicsApi.OpenGL, handle));
                        state.HasRenderer = false;
                        state.Context = 0;
                        state.Generation++;
                    }
    }

    private void Report(Exception error) { try { Faulted?.Invoke(error); } catch { /* Never unwind into native code. */ } }

    /// <remarks>Call on the application's GL thread while its context is current, or let the sink abandon lost-context resources.</remarks>
    public void Dispose()
    {
        lock (_disposeGate)
        {
            if (_disposed) return;
            _lifetime.StopAndDrain();
            lock (_surfaceGate)
            {
                var current = _surfaces.Count == 0 ? 0 : WindowsNative.wglGetCurrentContext();
                if (_surfaces.Any(pair => pair.Value.HasRenderer && pair.Key != current))
                    throw new InvalidOperationException("Release each GL context on its owning thread before disposing the WGL hook.");
                foreach (var (handle, state) in _surfaces)
                    if (state.HasRenderer)
                    {
                        _sink!.Release(new(GraphicsApi.OpenGL, handle));
                        state.HasRenderer = false;
                    }
                _surfaces.Clear();
            }
            _sink = null;
            Faulted = null;
            _disposed = true;
        }
    }

    /// <summary>Stops and drains frame callbacks; release outstanding GL sessions on their owning contexts.</summary>
    public void Quiesce() => _lifetime.StopAndDrain();

    private sealed class SurfaceState { internal nint Context; internal int Width, Height; internal long Generation; internal bool HasRenderer; }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int SwapDelegate(nint dc);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int MakeCurrentDelegate(nint dc, nint context);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int DeleteContextDelegate(nint context);
}
