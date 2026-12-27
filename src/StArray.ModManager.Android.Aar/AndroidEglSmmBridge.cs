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
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.ImGui;
using SeamCore;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Android.Aar;

/// <summary>One application-owned session. Configure outside render callbacks, with the old EGL context current when replacing it.</summary>
[Register("com/starray/modmanager/AndroidEglSmmBridge")]
public sealed class AndroidEglSmmBridge : Java.Lang.Object
{
    private readonly object _gate = new();
    private Session? _session;

    [Export("start")]
    public string Start(Context context, string? modDirectory) => Configure(context, modDirectory, null, null, true);

    [Export("startWithManager")]
    public string StartWithManager(Context context, string modDirectory, string managerDirectory)
        => StartCore(context, modDirectory, null, null, true, managerDirectory);

    [Export("configure")]
    public string Configure(Context context, string? modDirectory, string? stateDirectory, string? imGuiDirectory,
        bool enableEgl) => StartCore(context, modDirectory, stateDirectory, imGuiDirectory, enableEgl, null);

    private string StartCore(Context context, string? mods, string? state, string? imgui, bool egl, string? directory)
    {
        lock (_gate)
        {
            try
            {
                if (directory != null) directory = Path.GetFullPath(directory);
                if (_session != null && _session.Directory != directory)
                    throw new InvalidOperationException("Restart the game before switching manager versions.");
                _session ??= new Session(context, directory);
                Log.Info("StArray.ModManager", "Manager source: " + (directory ?? "APK"));
                return _session.Configure(context, mods, state, imgui, egl);
            }
            catch (Exception error)
            {
                Log.Error("StArray.ModManager", error.ToString());
                return "Error: " + error.GetBaseException().Message;
            }
        }
    }

    [Export("getState")]
    public string GetState() => _session?.GetState() ?? "NotStarted";

    [Export("setEglEnabled")]
    public string SetEglEnabled(bool enabled) => _session?.SetEglEnabled(enabled) ?? "NotStarted";

    [Export("releaseCurrentContext")]
    public string ReleaseCurrentContext() => _session?.ReleaseCurrentContext() ?? "NotStarted";

    [Export("stop")]
    public string Stop() => _session?.Stop() ?? "NotStarted";

    [Export("takeSearchKeyboardRequest")]
    public string? TakeSearchKeyboardRequest() => _session?.TakeSearchKeyboardRequest();

    [Export("submitSearchText")]
    public void SubmitSearchText(string text) => _session?.SubmitSearchText(text);

    [Export("sendTouch")]
    public bool SendTouch(float x, float y, int width, int height, int action)
        => _session?.SendTouch(x, y, width, height, action) ?? false;

    // Bind once across the load-context boundary. No manager-specific types cross it.
    private sealed class Session
    {
        internal readonly string? Directory;
        internal readonly Func<Context, string?, string?, string?, bool, string> Configure;
        internal readonly Func<string> GetState, Stop, ReleaseCurrentContext;
        internal readonly Func<bool, string> SetEglEnabled;
        internal readonly Func<string?> TakeSearchKeyboardRequest;
        internal readonly Action<string> SubmitSearchText;
        internal readonly Func<float, float, int, int, int, bool> SendTouch;

        internal Session(Context context, string? directory)
        {
            Directory = directory;
            var bootstrap = typeof(AndroidEglSmmBridge).Assembly;
            if (directory != null)
            {
                // Run the EGL glue itself inside the external context so even its direct
                // references to Seam and ManagerFactory bind to the downloaded copies.
                var loader = new ManagerLoadContext(directory);
                using var asset = context.Assets!.Open($"starray-modmanager/managed/{bootstrap.GetName().Name}.dll");
                using var bytes = new MemoryStream();
                asset.CopyTo(bytes);
                bytes.Position = 0;
                bootstrap = loader.LoadFromStream(bytes);
            }

            var type = bootstrap.GetType("StArray.ModManager.Android.Aar.EglSession", throwOnError: true)!;
            var target = Activator.CreateInstance(type)!;
            T Bind<T>(string name) where T : Delegate => type.GetMethod(name)!.CreateDelegate<T>(target);
            Configure = Bind<Func<Context, string?, string?, string?, bool, string>>(nameof(Configure));
            GetState = Bind<Func<string>>(nameof(GetState));
            Stop = Bind<Func<string>>(nameof(Stop));
            ReleaseCurrentContext = Bind<Func<string>>(nameof(ReleaseCurrentContext));
            SetEglEnabled = Bind<Func<bool, string>>(nameof(SetEglEnabled));
            TakeSearchKeyboardRequest = Bind<Func<string?>>(nameof(TakeSearchKeyboardRequest));
            SubmitSearchText = Bind<Action<string>>(nameof(SubmitSearchText));
            SendTouch = Bind<Func<float, float, int, int, int, bool>>(nameof(SendTouch));
        }
    }
}

internal sealed class EglSession
{
    private readonly object _gate = new();
    private IAndroidManager? _manager;
    private AndroidManagerPaths? _paths;
    private EglGraphicsHook? _egl;
    private ImGuiFrameSink? _sink;
    private SeamCooperativeCoordinator? _coordinator;
    private INativeHookFactory? _hooks;
    private InputTarget? _inputTarget;
    private string? _searchRequest;
    private string? _searchResult;
    private string _idle = "NotStarted";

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

    public string SetEglEnabled(bool enabled) => Execute(() => SetOverlay(enabled));

    private void SetOverlay(bool enabled)
    {
        if (_manager is null || _paths is null) throw new InvalidOperationException("Configure the manager first.");
        if (!enabled) { Detach(); return; }
        if (_egl is not null) return;
        Directory.CreateDirectory(_paths.ImGuiDirectory);
        var panel = (ModManagerPanel)_manager.CreatePanel(1);
        panel.RequestSearchEditor = text => Interlocked.Exchange(ref _searchRequest, text);
        try
        {
            _sink = new ImGuiFrameSink(new ImGuiFrontendOptions
            {
                IniFilePath = Path.Combine(_paths.ImGuiDirectory, "imgui.ini"),
                InitializeContext = panel.InitializeStyle,
                GetGlProcAddress = (_, name) => GetGlProcAddress(name),
                Draw = frame =>
                {
                    if (Interlocked.Exchange(ref _searchResult, null) is { } text)
                        panel.SetSearchText(text);
                    Volatile.Write(ref _inputTarget, new InputTarget(frame.Surface, frame.Width, frame.Height));
                    Gui.SetNextWindowPos(new ImVec2 { x = 20, y = 20 }, (int)ImGuiCond.ImGuiCond_FirstUseEver, default);
                    panel.Draw();
                }
            });
            _egl = AndroidGraphicsHooks.CreateEgl(_hooks!, _sink, error => Log.Error("StArray.ModManager", error.ToString()));
            _egl.Enable();
        }
        catch { Detach(); throw; }
    }

    public string ReleaseCurrentContext() => Execute(() => _egl?.ReleaseCurrentContext());

    public string? TakeSearchKeyboardRequest() => Interlocked.Exchange(ref _searchRequest, null);

    public void SubmitSearchText(string text)
    {
        lock (_gate)
            if (_egl is not null) Interlocked.Exchange(ref _searchResult, text);
    }

    /// <summary>Forward one Unity/Android pointer event. Actions are 0=down, 1=move, 2=up, 3=cancel.</summary>
    public unsafe bool SendTouch(float x, float y, int sourceWidth, int sourceHeight, int action)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || sourceWidth <= 0 || sourceHeight <= 0 || action is < 0 or > 3)
            return false;
        lock (_gate)
        {
            var target = Volatile.Read(ref _inputTarget);
            if (_sink is not { } sink || target is null || target.Width <= 0 || target.Height <= 0) return false;
            return sink.SendInput(target.Surface, io =>
            {
                ImGuiIO.AddMouseSourceEvent(io, ImGuiMouseSource.ImGuiMouseSource_TouchScreen);
                ImGuiIO.AddMousePosEvent(io, x * target.Width / sourceWidth, y * target.Height / sourceHeight);
                if (action is 0 or 2 or 3) ImGuiIO.AddMouseButtonEvent(io, 0, action == 0 ? (byte)1 : (byte)0);
            });
        }
    }

    private void Detach()
    {
        if (_egl is not null && !_egl.TrySuspendOnCurrentContext())
            throw new InvalidOperationException("Release EGL surfaces on their owning render threads before changing the overlay.");
        _egl?.Dispose();
        _egl = null;
        Volatile.Write(ref _inputTarget, null);
        Interlocked.Exchange(ref _searchRequest, null);
        Interlocked.Exchange(ref _searchResult, null);
        _sink?.Dispose();
        _sink = null;
    }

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

    private sealed record InputTarget(GraphicsSurface Surface, int Width, int Height);
}
