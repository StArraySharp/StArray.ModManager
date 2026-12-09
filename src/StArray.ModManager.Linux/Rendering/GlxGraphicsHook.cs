using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Linux.Rendering;

/// <summary>GLX swap interception. Wayland programs should use the EGL adapter instead.</summary>
public sealed class GlxGraphicsHook : IDisposable, IQuiescentResource
{
    private readonly object _gate = new();
    private readonly IGraphicsFrameSink _sink;
    private readonly Action<Exception>? _diagnostic;
    private readonly nint _library;
    private readonly GetCurrentContext _current;
    private readonly QueryDrawable _query;
    private readonly INativeHook<Swap> _swap;
    private readonly INativeHook<MakeCurrent> _makeCurrent;
    private readonly INativeHook<MakeContextCurrent> _makeContextCurrent;
    private readonly Dictionary<(nint Display, nint Drawable), (nint Context, uint Width, uint Height, long Generation)> _surfaces = new();
    private bool _disposed;
    private bool _suspended;
    [ThreadStatic] private static bool _rendering;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Swap(nint display, nint drawable);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetCurrentContext();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void QueryDrawable(nint display, nint drawable, int attribute, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MakeCurrent(nint display, nint drawable, nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MakeContextCurrent(nint display, nint draw, nint read, nint context);

    public GlxGraphicsHook(INativeHookFactory hooks, IGraphicsFrameSink sink,
        string libraryPath = "libGL.so.1", Action<Exception>? diagnostic = null)
    {
        _sink = sink;
        _diagnostic = diagnostic;
        _library = NativeLibrary.Load(libraryPath);
        _current = Marshal.GetDelegateForFunctionPointer<GetCurrentContext>(NativeLibrary.GetExport(_library, "glXGetCurrentContext"));
        _query = Marshal.GetDelegateForFunctionPointer<QueryDrawable>(NativeLibrary.GetExport(_library, "glXQueryDrawable"));
        _swap = hooks.Create(NativeLibrary.GetExport(_library, "glXSwapBuffers"), new Swap(OnSwap));
        _makeCurrent = hooks.Create(NativeLibrary.GetExport(_library, "glXMakeCurrent"), new MakeCurrent(OnMakeCurrent));
        _makeContextCurrent = hooks.Create(NativeLibrary.GetExport(_library, "glXMakeContextCurrent"), new MakeContextCurrent(OnMakeContextCurrent));
    }

    public void Enable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _makeCurrent.Enable();
        _makeContextCurrent.Enable();
        _swap.Enable();
    }

    private int OnMakeCurrent(nint display, nint drawable, nint context)
    {
        try { if (_current() != context) ReleaseCurrentContext(); }
        catch (Exception error) { Report(error); }
        return _makeCurrent.Original(display, drawable, context);
    }

    private int OnMakeContextCurrent(nint display, nint draw, nint read, nint context)
    {
        try { if (_current() != context) ReleaseCurrentContext(); }
        catch (Exception error) { Report(error); }
        return _makeContextCurrent.Original(display, draw, read, context);
    }

    /// <summary>Release resources with their GL context current before shutdown/context abandonment.</summary>
    public void ReleaseCurrentContext()
    {
        nint current = _current();
        lock (_gate)
        {
            foreach (var pair in _surfaces.Where(p => p.Value.Context == current).ToArray())
            {
                _sink.Release(new GraphicsSurface(GraphicsApi.OpenGL, pair.Key.Drawable));
                _surfaces.Remove(pair.Key);
            }
        }
    }

    private void OnSwap(nint display, nint drawable)
    {
        if (!_rendering && !_disposed && !_suspended)
        {
            _rendering = true;
            try
            {
                nint context = _current();
                if (context != 0)
                {
                    _query(display, drawable, 0x801D, out uint width);
                    _query(display, drawable, 0x801E, out uint height);
                    if (!_disposed && width > 0 && height > 0 && width <= int.MaxValue && height <= int.MaxValue)
                    lock (_gate)
                    if (!_disposed && !_suspended)
                    {
                        var target = new GraphicsSurface(GraphicsApi.OpenGL, drawable);
                        long generation = 1;
                        if (_surfaces.TryGetValue((display, drawable), out var old))
                        {
                            generation = old.Generation;
                            if (old.Context != context)
                                throw new InvalidOperationException("Release the previous GLX context before reusing its drawable.");
                            if (old.Width != width || old.Height != height)
                            { _sink.Release(target); generation++; }
                        }
                        _surfaces[(display, drawable)] = (context, width, height, generation);
                        _sink.Render(new GraphicsFrame(target, display, context, 0, 0, (int)width, (int)height, generation));
                    }
                }
            }
            catch (Exception error) { Report(error); }
            finally { _rendering = false; }
        }
        _swap.Original(display, drawable);
    }

    public void Dispose()
    {
        Quiesce();
        lock (_gate)
        {
            if (_disposed) return;
            ReleaseCurrentContext();
            if (_surfaces.Count != 0)
                throw new InvalidOperationException("Release remaining GLX surfaces on their owning render threads before disposing the adapter.");
            _disposed = true;
            _swap.Dispose();
            _makeContextCurrent.Dispose();
            _makeCurrent.Dispose();
            _surfaces.Clear();
        }
    }

    public void Quiesce()
    {
        lock (_gate)
        {
            _suspended = true;
            _swap.Disable();
            _makeContextCurrent.Disable();
            _makeCurrent.Disable();
        }
        foreach (var resource in new IDisposable[] { _swap, _makeCurrent, _makeContextCurrent }.OfType<IQuiescentResource>())
            resource.Quiesce();
    }

    private void Report(Exception error) { try { _diagnostic?.Invoke(error); } catch { } }
}
