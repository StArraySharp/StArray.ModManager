using Android.Content;
using Android.Runtime;
using Android.Util;
using Java.Interop;
using ImGui4NET;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Android.Rendering;
using StArray.ModManager.Android.Manager;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.ImGui;
using StArray.ModManager.Platforms.Posix;
using SeamCore;
using Uri = Android.Net.Uri;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Android.Aar;

/// <summary>Java-callable AAR entry point. It owns the manager, ImGui sink and EGL hook.</summary>
[Register("com/starray/modmanager/AndroidEglSmmBridge")]
public sealed class AndroidEglSmmBridge : Java.Lang.Object
{
    private IAndroidManager? _manager;
    private EglGraphicsHook? _egl;
    private ImGuiFrameSink? _sink;
    private SeamCooperativeCoordinator? _coordinator;
    private bool _drawn;

    [Export("start")]
    public string Start(Context context, string? modDirectory)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_manager is not null) return _egl is null ? "Running" : "RunningEgl";
        if (!AdoFaiModManagerBootstrap.IsEnabled) return "Disabled";

        _coordinator = new SeamCooperativeCoordinator();
        var hooks = new SeamNativeHookFactory(_coordinator);
        var application = context.ApplicationContext ?? context;
        var applicationServices = new HookServices(hooks);
        var factory = new ManagerFactory();
        _manager = factory.Create(application, static () => Task.FromResult<Uri?>(null), applicationServices);
        _manager.Initialize();
        _sink = CreateImGuiSink(_manager.CreatePanel(1));
        _egl = AndroidGraphicsHooks.CreateEgl(hooks, _sink,
            error => Log.Error("StArray.ModManager", error.ToString()));
        _egl.Install();
        return "RunningEgl";
    }

    [Export("stop")]
    public string Stop()
    {
        _egl?.Dispose();
        _egl = null;
        _sink?.Dispose();
        _sink = null;
        _manager?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _manager = null;
        _coordinator?.Dispose();
        _coordinator = null;
        return "Stopped";
    }

    [Export("getState")]
    public string GetState() => _manager is null ? "NotStarted" : "RunningEgl";

    private ImGuiFrameSink CreateImGuiSink(IAndroidManagerPanel panel) => new(new ImGuiFrontendOptions
    {
        GetGlProcAddress = (_, name) => GetGlProcAddress(name),
        Draw = frame =>
        {
            if (!_drawn)
            {
                panel.InitializeStyle();
                Gui.SetNextWindowPos(new ImVec2 { x = 20, y = 20 }, default, default);
                _drawn = true;
            }
            panel.Draw();
        }
    });

    [System.Runtime.InteropServices.DllImport("libEGL.so", EntryPoint = "eglGetProcAddress")]
    private static extern nint GetGlProcAddress([System.Runtime.InteropServices.MarshalAs(
        System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name);

    private sealed class HookServices(INativeHookFactory hooks) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(INativeHookFactory) ? hooks : null;
    }
}
