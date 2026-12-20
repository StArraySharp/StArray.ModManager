using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Android.Rendering;
using StArray.ModManager.Platforms.Posix;

namespace StArray.ModManager.Android.Hosting;

/// <summary>Installs the Android EGL interception on the host process.</summary>
public sealed class AndroidEglHookController : IDisposable
{
    private readonly EglGraphicsHook _hook;
    private int _disposed;

    public AndroidEglHookController(INativeHookFactory hooks, IGraphicsFrameSink? sink = null,
        Action<Exception>? diagnostic = null)
    {
        _hook = AndroidGraphicsHooks.CreateEgl(hooks, sink ?? EmptyGraphicsFrameSink.Instance, diagnostic);
        _hook.Install();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _hook.Dispose();
    }

    private sealed class EmptyGraphicsFrameSink : IGraphicsFrameSink
    {
        public static readonly EmptyGraphicsFrameSink Instance = new();
        public void Render(in GraphicsFrame frame) { }
        public void Release(GraphicsSurface surface) { }
    }
}
