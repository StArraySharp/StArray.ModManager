using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.DXGI;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hosting;
using StArray.ModManager.ImGui;
using StArray.ModManager.Windows.Rendering;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Windows.Bootstrap;

/// <summary>
/// Process-owned Corehold graphics bridge. Pausing retires ImGui resources while keeping native
/// swapchain/queue observation alive; resuming must not guess an existing D3D12 chain's queue.
/// </summary>
internal sealed class CoreholdGraphicsSession : IDisposable
{
    private readonly object _lifecycle = new();
    private readonly CoreholdOptions _options;
    private readonly INativeHookFactory _hooks;
    private readonly Action<string, Exception?> _diagnostic;
    private readonly FrontendGate _frontend;
    private WglGraphicsHook? _wgl;
    private DirectXGraphicsHook? _directX;
    private bool _started, _disposed, _wglInstalled, _directXInstalled;

    internal CoreholdGraphicsSession(CoreholdOptions options, ModManagerHost host,
        INativeHookFactory hooks, Action<string, Exception?> diagnostic)
    {
        _options = options;
        _hooks = hooks;
        _diagnostic = diagnostic;
        _frontend = new FrontendGate(host, options.PanelVisible);
    }

    internal void Start()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started) return;
            // Publish driver owners before enabling so a failed installation remains cleanable.
            if ((_options.Graphics & CoreholdGraphicsApi.OpenGL) != 0 && !_wglInstalled)
            {
                // Failed driver installation is terminal for that driver's hook lifetime.
                // Keep its owner until cleanup succeeds, then retry with a fresh driver.
                _wgl?.Dispose();
                _wgl = new WglGraphicsHook(_hooks, _frontend);
                _wgl.Faulted += OnFault;
                _wgl.Install();
                _wglInstalled = true;
            }
            var directX = (_options.Graphics & CoreholdGraphicsApi.Direct3D11) != 0
                ? DirectXHookApis.Direct3D11 : 0;
            if ((_options.Graphics & CoreholdGraphicsApi.Direct3D12) != 0)
                directX |= DirectXHookApis.Direct3D12;
            if (directX != 0 && !_directXInstalled)
            {
                _directX?.Dispose();
                _directX = new DirectXGraphicsHook(_hooks, _frontend);
                _directX.Faulted += OnFault;
                _directX.Install(directX);
                _directXInstalled = true;
            }
            _started = true;
        }
    }

    /// <summary>
    /// Stops drawing and retires all frontend GPU resources. GL retirement occurs on its owning
    /// render thread at the next swap/context-release opportunity. Failure retains ownership and
    /// can be retried; do not stop the associated Host until this method succeeds.
    /// </summary>
    internal void Pause()
    {
        lock (_lifecycle)
        {
            if (_disposed) return;
            _frontend.Pause(TimeSpan.FromSeconds(5));
        }
    }

    internal void Resume(ModManagerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // A previous Start can fail after another API's driver already succeeded. Reuse
            // the successful driver and retire/recreate only the failed installation.
            if (!_started) Start();
            _frontend.Resume(host);
        }
    }

    internal void SetVisible(bool visible) => _frontend.SetVisible(visible);

    internal long RenderedFrames => _frontend.RenderedFrames;
    internal int ActiveSurfaceCount => _frontend.ActiveSurfaceCount;

    private void OnFault(Exception error)
    {
        try { _diagnostic("Corehold graphics callback failed.", error); }
        catch { /* Logging cannot unwind into the application's graphics API. */ }
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed) return;
            _frontend.Pause(TimeSpan.FromSeconds(5));
            // Final disposal is separate from a Corehold Shutdown/Pause. The WGL driver requires
            // every previously current context to have had its lifecycle release opportunity.
            _wgl?.Dispose();
            _directX?.Dispose();
            _frontend.Dispose();
            _wgl = null;
            _directX = null;
            _disposed = true;
        }
    }

    /// <summary>
    /// Serializes frontend operations and permits a worker-thread pause without deleting GL
    /// objects on that worker. The native hooks continue to forward/observe while paused.
    /// </summary>
    private sealed unsafe class FrontendGate : IGraphicsFrameSink, IDisposable
    {
        private readonly object _gate = new();
        private readonly ConcurrentDictionary<GraphicsSurface, GraphicsFrame> _surfaces = new();
        private readonly ImGuiFrameSink _sink;
        private ModManagerHost? _host;
        private bool _paused, _disposed;
        private GraphicsApi? _frontendApi;
        private int _visible;
        private long _renderedFrames;
        [ThreadStatic] private static HashSet<FrontendGate>? _rendering;

        internal long RenderedFrames => Interlocked.Read(ref _renderedFrames);
        internal int ActiveSurfaceCount { get { lock (_gate) return _surfaces.Count; } }

        internal FrontendGate(ModManagerHost host, bool visible)
        {
            _host = host;
            _visible = visible ? 1 : 0;
            _sink = new ImGuiFrameSink(new ImGuiFrontendOptions
            {
                Draw = Draw,
                GetGlProcAddress = (_, name) => WglGraphicsHook.GetProcAddress(name),
                CreatePlatformBackend = CreatePlatformBackend
            });
        }

        public void Render(in GraphicsFrame frame)
        {
            // A GL driver can synchronously delegate work to a thread that presents through
            // DXGI. Waiting for this lock on that driver thread would deadlock the GL caller.
            // Missing one overlay frame is safe; do not claim ownership until entry succeeds.
            if (!Monitor.TryEnter(_gate)) return;
            try
            {
                if (_disposed) return;
                if (_paused)
                {
                    ReleaseCore(frame.Surface);
                    return;
                }
                // One frontend session uses one graphics API. A GL implementation can use
                // DXGI on an internal worker; rendering both APIs would retain DX buffers
                // whose Resize then waits for this lock while GL waits for that worker.
                // Observe all selected APIs, but draw only through the first active one.
                if (_frontendApi is not null && _frontendApi != frame.Surface.Api) return;
                _frontendApi ??= frame.Surface.Api;
                var rendering = _rendering ??= [];
                if (!rendering.Add(this)) return;
                // Retain ownership even if renderer initialization or submission partially fails.
                _surfaces[frame.Surface] = frame;
                try
                {
                    _sink.Render(frame);
                    Interlocked.Increment(ref _renderedFrames);
                }
                finally { rendering.Remove(this); }
            }
            finally { Monitor.Exit(_gate); }
        }

        public void Release(GraphicsSurface surface)
        {
            // Native drivers also report unrendered/contending surfaces. Do not wait for the
            // frontend lock when this integration never owned resources for that surface.
            if (!_surfaces.ContainsKey(surface)) return;
            lock (_gate) ReleaseCore(surface);
        }

        private void ReleaseCore(GraphicsSurface surface)
        {
            if (!_surfaces.ContainsKey(surface)) return;
            _sink.Release(surface);
            _surfaces.TryRemove(surface, out _);
            Monitor.PulseAll(_gate);
        }

        internal void Pause(TimeSpan glTimeout)
        {
            if (_rendering?.Contains(this) == true)
                throw new InvalidOperationException("Pause Corehold outside its graphics callback.");
            lock (_gate)
            {
                if (_disposed) return;
                _paused = true;
                // Frontend shutdown must no longer keep a stopped Host or collectible Mods alive.
                _host = null;
                nint current = 0;
                if (_surfaces.Keys.Any(s => s.Api == GraphicsApi.OpenGL)) current = wglGetCurrentContext();
                foreach (var (surface, frame) in _surfaces.ToArray())
                    if (surface.Api != GraphicsApi.OpenGL || frame.Context == current)
                        ReleaseCore(surface);

                var started = Stopwatch.GetTimestamp();
                while (_surfaces.Keys.Any(s => s.Api == GraphicsApi.OpenGL))
                {
                    var remaining = glTimeout - Stopwatch.GetElapsedTime(started);
                    if (remaining <= TimeSpan.Zero)
                        throw new TimeoutException("Corehold is waiting for the owning OpenGL thread to swap or release its context. The graphics session remains paused and owned; retry Shutdown after the render thread runs.");
                    Monitor.Wait(_gate, remaining);
                }
            }
        }

        internal void Resume(ModManagerHost host)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_surfaces.Count != 0)
                    throw new InvalidOperationException("Retire the previous Corehold frontend resources before resuming.");
                _host = host;
                _paused = false;
            }
        }

        internal void SetVisible(bool visible) => Volatile.Write(ref _visible, visible ? 1 : 0);

        private void Draw(GraphicsFrame frame)
        {
            var host = _host;
            if (host is null || Volatile.Read(ref _visible) == 0) return;
            Gui.Begin("StArray.ModManager");
            try
            {
                Gui.TextUnformatted($"Host: {host.State} | Graphics: {frame.Surface.Api}");
                var mods = host.Mods;
                Gui.TextUnformatted($"Loaded Mods: {mods.Count}");
                foreach (var mod in mods)
                    Gui.TextUnformatted($"{mod.Name} ({mod.Id}) - {mod.Version}");
            }
            finally { Gui.End(); }
        }

        private static IImGuiPlatformBackend? CreatePlatformBackend(GraphicsFrame frame)
        {
            nint window;
            if (frame.Surface.Api == GraphicsApi.OpenGL)
                window = WindowFromDC(frame.Device);
            else
            {
                SwapChainDesc desc;
                int result = ((IDXGISwapChain*)frame.Surface.Handle)->GetDesc(&desc);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
                window = desc.OutputWindow;
            }
            return window == 0 ? null : ImGuiPlatformBackends.Win32(window,
                openGl: frame.Surface.Api == GraphicsApi.OpenGL);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                if (_surfaces.Count != 0)
                    throw new InvalidOperationException("Pause and retire all Corehold frontend surfaces before disposal.");
                _sink.Dispose();
                _host = null;
                _disposed = true;
            }
        }

        [DllImport("opengl32.dll", ExactSpelling = true)] private static extern nint wglGetCurrentContext();
        [DllImport("user32.dll", ExactSpelling = true)] private static extern nint WindowFromDC(nint dc);
    }
}
