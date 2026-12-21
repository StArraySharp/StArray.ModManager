using Android.Content;
using Android.Runtime;
using Android.Util;
using Java.Interop;
using ImGui4NET;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Android.Rendering;
using StArray.ModManager.Android.Manager;
using StArray.ModManager.Platforms.Posix;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.ImGui;
using SeamCore;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Android.Aar;

/// <summary>One application-owned session. Configure outside render callbacks, with the old EGL context current when replacing it.</summary>
[Register("com/starray/modmanager/AndroidEglSmmBridge")]
public sealed class AndroidEglSmmBridge : Java.Lang.Object
{
    private readonly object _gate = new();
    private IAndroidManager? _manager;
    private AndroidManagerPaths? _paths;
    private EglGraphicsHook? _egl;
    private ImGuiFrameSink? _sink;
    private SeamCooperativeCoordinator? _coordinator;
    private INativeHookFactory? _hooks;
    private string _idle = "NotStarted";

    [Export("start")]
    public string Start(Context context, string? modDirectory) => Configure(context, modDirectory, null, null, true);

    [Export("configure")]
    public string Configure(Context context, string? modDirectory, string? stateDirectory, string? imGuiDirectory,
        bool enableEgl) => Execute(() =>
    {
        var app = context.ApplicationContext ?? context;
        var root = app.FilesDir?.AbsolutePath ?? throw new IOException("No application files directory.");
        string Resolve(string? value, string fallback)
        {
            if (value is not null && string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Empty directory.");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value ?? fallback, root));
        }
        var paths = new AndroidManagerPaths(Resolve(modDirectory, "mods"), Resolve(stateDirectory, "mod-manager"),
            Resolve(imGuiDirectory, "imgui"));
        Directory.CreateDirectory(paths.ModDirectory);
        Directory.CreateDirectory(paths.StateDirectory);
        if (enableEgl) Directory.CreateDirectory(paths.ImGuiDirectory);

        if (_manager is null || _paths?.ModDirectory != paths.ModDirectory || _paths.StateDirectory != paths.StateDirectory)
        {
            StopCore();
            try
            {
                _coordinator = new SeamCooperativeCoordinator();
                _hooks = new SeamNativeHookFactory(_coordinator);
                var services = new HookServices(_hooks);
                _manager = Task.Run(() => new ManagerFactory().StartAsync(app, services, paths)).GetAwaiter().GetResult();
            }
            catch { StopCore(); throw; }
        }
        else if (_paths.ImGuiDirectory != paths.ImGuiDirectory) Detach();
        _paths = paths;
        SetOverlay(enableEgl);
    });

    [Export("setEglEnabled")]
    public string SetEglEnabled(bool enabled) => Execute(() => SetOverlay(enabled));

    private void SetOverlay(bool enabled)
    {
        if (_manager is null || _paths is null) throw new InvalidOperationException("Configure the manager first.");
        if (!enabled) { Detach(); return; }
        if (_egl is not null) return;
        Directory.CreateDirectory(_paths.ImGuiDirectory);
        var panel = _manager.CreatePanel(1);
        try
        {
            _sink = new ImGuiFrameSink(new ImGuiFrontendOptions
            {
                IniFilePath = Path.Combine(_paths.ImGuiDirectory, "imgui.ini"),
                InitializeContext = panel.InitializeStyle,
                GetGlProcAddress = (_, name) => GetGlProcAddress(name),
                Draw = _ =>
                {
                    Gui.SetNextWindowPos(new ImVec2 { x = 20, y = 20 }, (int)ImGuiCond.ImGuiCond_FirstUseEver, default);
                    panel.Draw();
                }
            });
            _egl = AndroidGraphicsHooks.CreateEgl(_hooks!, _sink, error => Log.Error("StArray.ModManager", error.ToString()));
            _egl.Enable();
        }
        catch { Detach(); throw; }
    }

    [Export("releaseCurrentContext")]
    public string ReleaseCurrentContext() => Execute(() => _egl?.ReleaseCurrentContext());

    private void Detach()
    {
        if (_egl is not null && !_egl.TrySuspendOnCurrentContext())
            throw new InvalidOperationException("Release EGL surfaces on their owning render threads before changing the overlay.");
        _egl?.Dispose();
        _egl = null;
        _sink?.Dispose();
        _sink = null;
    }

    [Export("stop")]
    public string Stop() => Execute(StopCore);

    private void StopCore()
    {
        Detach();
        if (_manager is { } manager) Task.Run(async () => await manager.DisposeAsync()).GetAwaiter().GetResult();
        _manager = null;
        _paths = null;
        _hooks = null;
        _coordinator?.Dispose();
        _coordinator = null;
        _idle = "Stopped";
    }

    [Export("getState")]
    public string GetState()
    {
        lock (_gate)
        {
            if (_manager is not IImGuiModManager manager) return _idle;
            var state = manager.State.ToString();
            return state == "Running" && _egl is not null ? "RunningEgl" : state;
        }
    }

    private string Execute(Action operation)
    {
        lock (_gate)
        {
            try { operation(); return GetState(); }
            catch (Exception error)
            {
                Log.Error("StArray.ModManager", error.ToString());
                return "Error: " + error.GetBaseException().Message;
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("libEGL.so", EntryPoint = "eglGetProcAddress")]
    private static extern nint GetGlProcAddress([System.Runtime.InteropServices.MarshalAs(
        System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name);

    private sealed class HookServices(INativeHookFactory hooks) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(INativeHookFactory) ? hooks : null;
    }
}
