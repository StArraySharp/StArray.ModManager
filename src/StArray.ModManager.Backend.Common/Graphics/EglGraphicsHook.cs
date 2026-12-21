using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Platforms.Posix;

/// <summary>EGL and swap-with-damage interception, shared by Linux EGL and Android.</summary>
public sealed unsafe class EglGraphicsHook : IDisposable, IQuiescentResource
{
    private readonly INativeHookFactory _hooks;
    private readonly IGraphicsFrameSink _sink;
    private readonly Action<Exception>? _diagnostic;
    private readonly nint _library;
    private readonly object _gate = new();
    private readonly object _lifecycle = new();
    private readonly Dictionary<(nint Display, nint Surface), State> _surfaces = new();
    private readonly List<IDisposable> _installed = new();
    private readonly List<Action> _disableHooks = new();
    private readonly QuerySurface _query;
    private readonly GetCurrentContext _currentContext;
    private readonly QueryApi _queryApi;
    private INativeHook<Swap>? _swap;
    private INativeHook<DestroySurface>? _destroy;
    private INativeHook<GetProcAddress>? _getProc;
    private INativeHook<MakeCurrent>? _makeCurrent;
    private readonly Dictionary<string, INativeHook<SwapWithDamage>> _damage = new(StringComparer.Ordinal);
    private readonly HashSet<nint> _damageTargets = new();
    private bool _disposed;
    private bool _suspended;
    [ThreadStatic] private static bool _rendering;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint Swap(nint display, nint surface);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint SwapWithDamage(nint display, nint surface, nint rectangles, int rectangleCount);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint DestroySurface(nint display, nint surface);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint QuerySurface(nint display, nint surface, int attribute, out int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetCurrentContext();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint QueryApi();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint MakeCurrent(nint display, nint draw, nint read, nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetProcAddress(nint name);
    private sealed record State(GraphicsApi Api, nint Context, int Width, int Height, long Generation);

    public EglGraphicsHook(INativeHookFactory hooks, IGraphicsFrameSink sink,
        string libraryPath = "libEGL.so", Action<Exception>? diagnostic = null)
    {
        _hooks = hooks;
        _sink = sink;
        _diagnostic = diagnostic;
        _library = NativeLibrary.Load(libraryPath);
        try
        {
            _query = Get<QuerySurface>("eglQuerySurface");
            _currentContext = Get<GetCurrentContext>("eglGetCurrentContext");
            _queryApi = Get<QueryApi>("eglQueryAPI");
        }
        catch
        {
            NativeLibrary.Free(_library);
            throw;
        }
    }

    public void Install()
    {
        lock (_lifecycle)
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_swap is not null) return;
            try
            {
                _swap = Add("eglSwapBuffers", new Swap(OnSwap));
                _destroy = Add("eglDestroySurface", new DestroySurface(OnDestroySurface));
                _getProc = Add("eglGetProcAddress", new GetProcAddress(OnGetProcAddress));
                _makeCurrent = Add("eglMakeCurrent", new MakeCurrent(OnMakeCurrent));
                foreach (string name in new[] { "eglSwapBuffersWithDamageKHR", "eglSwapBuffersWithDamageEXT" })
                    if (NativeLibrary.TryGetExport(_library, name, out nint address)) InstallDamage(name, address, enable: false);
            }
            catch { Dispose(); throw; }
        }
    }

    private T Get<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, name));

    private INativeHook<T> Add<T>(string name, T detour) where T : Delegate
    {
        var hook = _hooks.Create(NativeLibrary.GetExport(_library, name), detour);
        // Publish before enabling: another render thread can enter immediately.
        _installed.Add(hook);
        _disableHooks.Add(hook.Disable);
        return hook;
    }

    /// <summary>Enable only after all original-function holders are published.</summary>
    public void Enable()
    {
        lock (_lifecycle)
        {
            Install();
            if (_suspended) throw new InvalidOperationException("The EGL adapter has already been quiesced.");
            try
            {
                _swap!.Enable();
                _destroy!.Enable();
                _makeCurrent!.Enable();
                lock (_gate) foreach (var hook in _damage.Values) hook.Enable();
                // Enable dynamic extension discovery last to avoid enabling a new hook twice.
                _getProc!.Enable();
            }
            catch
            {
                Quiesce();
                throw;
            }
        }
    }

    private uint OnSwap(nint display, nint surface)
    {
        if (_rendering) return _swap!.Original(display, surface);
        _rendering = true;
        try { Render(display, surface, out _, out _); return _swap!.Original(display, surface); }
        finally { _rendering = false; }
    }

    private void InstallDamage(string name, nint address, bool enable)
    {
        lock (_gate)
        {
            if (_disposed || _suspended || _damage.ContainsKey(name) || _damageTargets.Contains(address)) return;
            INativeHook<SwapWithDamage>? hook = null;
            SwapWithDamage detour = (display, surface, rectangles, count) =>
            {
                if (_rendering) return hook!.Original(display, surface, rectangles, count);
                _rendering = true;
                try
                {
                    if (Render(display, surface, out int width, out int height))
                    {
                        // The application's damage rectangles do not include newly drawn overlay
                        // pixels. Advertise the complete drawable to preserve UI moves/resizes.
                        int* full = stackalloc int[4] { 0, 0, width, height };
                        return hook!.Original(display, surface, (nint)full, 1);
                    }
                    return hook!.Original(display, surface, rectangles, count);
                }
                finally { _rendering = false; }
            };
            hook = _hooks.Create(address, detour);
            _damageTargets.Add(address);
            _damage.Add(name, hook);
            _installed.Add(hook);
            _disableHooks.Add(hook.Disable);
            if (enable) hook.Enable();
        }
    }

    private nint OnGetProcAddress(nint name)
    {
        nint address = _getProc!.Original(name);
        try
        {
            string? text = Marshal.PtrToStringUTF8(name);
            if (address != 0 && text is "eglSwapBuffersWithDamageKHR" or "eglSwapBuffersWithDamageEXT")
                InstallDamage(text, address, enable: true);
        }
        catch (Exception error) { Report(error); }
        return address;
    }

    private bool Render(nint display, nint surface, out int width, out int height)
    {
        width = height = 0;
        bool attempted = false;
        if (_disposed || _suspended) return false;
        try
        {
            nint context = _currentContext();
            if (context == 0 || _query(display, surface, 0x3057, out width) == 0 ||
                _query(display, surface, 0x3056, out height) == 0 || width <= 0 || height <= 0) return false;
            lock (_gate)
            {
                if (_disposed || _suspended) return false;
                GraphicsApi api = _queryApi() == 0x30A2 ? GraphicsApi.OpenGL : GraphicsApi.OpenGLES;
                var target = new GraphicsSurface(api, surface);
                var key = (display, surface);
                long generation = 1;
                if (_surfaces.TryGetValue(key, out var state))
                {
                    generation = state.Generation;
                    if (state.Context != context)
                        throw new InvalidOperationException("Release this EGL surface with its old context current before reusing it in a new context.");
                    if (state.Width != width || state.Height != height)
                    {
                        _sink.Release(target);
                        generation++;
                    }
                }
                _surfaces[key] = new State(api, context, width, height, generation);
                // Even a renderer which throws may already have modified part of the image.
                // The swap-with-damage caller must still advertise that overlay damage.
                attempted = true;
                _sink.Render(new GraphicsFrame(target, display, context, 0, 0, width, height, generation));
                return true;
            }
        }
        catch (Exception error) { Report(error); return attempted; }
    }

    private uint OnMakeCurrent(nint display, nint draw, nint read, nint context)
    {
        try { if (_currentContext() != context) ReleaseCurrentContext(); }
        catch (Exception error) { Report(error); }
        return _makeCurrent!.Original(display, draw, read, context);
    }

    /// <summary>Call on each owning render thread before disposing the adapter or abandoning a context.</summary>
    public void ReleaseCurrentContext()
    {
        nint context = _currentContext();
        lock (_gate)
        {
            foreach (var pair in _surfaces.Where(p => p.Value.Context == context).ToArray())
            {
                _sink.Release(new GraphicsSurface(pair.Value.Api, pair.Key.Surface));
                _surfaces.Remove(pair.Key);
            }
        }
    }

    /// <summary>Reject a live reconfiguration on the wrong EGL thread without disabling the hook.</summary>
    public bool TrySuspendOnCurrentContext()
    {
        lock (_gate)
        {
            if (_surfaces.Count != 0)
            {
                var context = _currentContext();
                if (_surfaces.Values.Any(surface => surface.Context != context)) return false;
            }
            _suspended = true;
            return true;
        }
    }

    private uint OnDestroySurface(nint display, nint surface)
    {
        try
        {
            lock (_gate)
                if (_surfaces.TryGetValue((display, surface), out var state) && state.Context == _currentContext())
                { _sink.Release(new GraphicsSurface(state.Api, surface)); _surfaces.Remove((display, surface)); }
        }
        catch (Exception error) { Report(error); }
        return _destroy!.Original(display, surface);
    }

    private void Report(Exception error)
    {
        try { _diagnostic?.Invoke(error); } catch { /* Never throw through a native graphics callback. */ }
    }

    public void Dispose()
    {
        Quiesce();
        lock (_gate)
        {
            if (_disposed) return;
            ReleaseCurrentContext();
            if (_surfaces.Count != 0)
                throw new InvalidOperationException("Release remaining EGL surfaces on their owning render threads before disposing the adapter.");
            _disposed = true;
            for (int i = _installed.Count - 1; i >= 0; i--) _installed[i].Dispose();
            _surfaces.Clear();
            // Keep libEGL loaded: already-bound native callers and retained hook trampolines use it.
        }
    }

    public void Quiesce()
    {
        IQuiescentResource[] resources;
        lock (_lifecycle)
        lock (_gate)
        {
            _suspended = true;
            foreach (var disable in _disableHooks) disable();
            resources = _installed.OfType<IQuiescentResource>().ToArray();
        }
        foreach (var resource in resources) resource.Quiesce();
    }
}
