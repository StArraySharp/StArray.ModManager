using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hosting;
using StArray.ModManager.Backend.Unity;

namespace StArray.ModManager.Windows.Bootstrap;

/// <summary>The CoreCLR and native graphics dispatchers belong to the process, not the individual Host.</summary>
internal sealed class CoreholdSession(CoreholdOptions options) : ICoreholdSession
{
    private ModManagerHost? _host;
    private CoreholdLog? _log;
    private CoreholdNativeLibraries? _native;
    private CoreholdGraphicsSession? _graphics;
    private CoreholdImGuiManager? _uiManager;
    private INativeHookFactory? _hooks;
    private UnityBackendSession? _unity;
    // Corehold's managed entry has no native ConfigurePatching bridge. Keep one
    // process-lifetime coordinator so graphics hooks can install from the entry.
    private readonly SeamCooperativeCoordinator _patchCoordinator = new();
    private readonly object _hooksGate = new();
    public ModManagerHost? Host => Volatile.Read(ref _host);

    public void Start()
    {
        _log ??= new CoreholdLog(options.LogPath);
        _native ??= new CoreholdNativeLibraries(options, Diagnostic);
        _uiManager ??= new CoreholdImGuiManager(options, Diagnostic);
        StartHost();
        _uiManager.Attach(_host!);
        if (options.Graphics != CoreholdGraphicsApi.None)
        {
            // Publish ownership before installing any hooks so rollback can retire partial setup.
            _graphics = new CoreholdGraphicsSession(options, _uiManager, Hooks, Diagnostic);
            _graphics.Start();
        }
        Diagnostic($"Started Host with {_host!.Mods.Count} Mod(s); graphics={options.Graphics}.", null);
    }

    private INativeHookFactory Hooks
    {
        get { lock (_hooksGate) return _hooks ??= new SeamNativeHookFactory(_patchCoordinator); }
    }
    private void Diagnostic(string message, Exception? error) => _log?.Write(message, error);

    private void StartHost()
    {
        if (_host is not null) throw new InvalidOperationException("The previous Host still owns resources; finish Shutdown first.");
        if (options.UseUnity) _unity ??= UnityBackendSession.AttachAsync(new() { Il2CppGcHandleAbi = options.UnityGcHandleAbi }).GetAwaiter().GetResult();
        var builder = ModManagerHost.CreateBuilder(options.BaseDirectory)
            .UseModDataDirectory(options.DataDirectory)
            .UseServices(new PlatformServices(this))
            .UseDiagnostics(Diagnostic)
            .ShareAssembly(typeof(SeamNativeHookFactory).Assembly)
            .ShareAssembly(typeof(CoreholdEntry).Assembly);
        if (_unity is not null) builder.ShareAssembly(typeof(UnityBackendSession).Assembly);
        if (options.InstallDirectory is not null) builder.UseModInstallDirectory(options.InstallDirectory);
        if (_uiManager is not null)
            builder.AddModSource(_uiManager.CreateSource());
        else
            foreach (var path in options.ModDirectories) builder.AddModDirectory(path);
        // Explicitly share the selected frontend contracts to avoid a second native ImGui identity
        // when graphics Mods bring adjacent dependency copies into their private ALC.
        if (options.Graphics != CoreholdGraphicsApi.None)
        {
            builder.ShareAssembly(typeof(global::ImGui4NET.ImGui).Assembly)
                .ShareAssembly(typeof(global::StArray.ModManager.ImGui.ImGuiFrameSink).Assembly);
        }
        Volatile.Write(ref _host, builder.Build());
        _host.StartAsync().GetAwaiter().GetResult();
    }

    public void Shutdown()
    {
        // Keep the drivers observing DX12 factories/queues while drawing is paused. Rebuilding
        // just those hooks on Resume would lose the queue of already-existing swapchains.
        _graphics?.Pause();
        if (_host is not null)
        {
            _host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Volatile.Write(ref _host, null);
        }
        _unity?.Dispose();
        _unity = null;
        Diagnostic("Stopped Mods and frontend. CoreCLR and graphics dispatch remain resident.", null);
        // Native handles remain resident because the CLR caches P/Invoke bindings. Resolver
        // registrations and graphics drivers are part of this process-owned integration session.
        _log?.Dispose();
        _log = null;
    }

    public void Resume()
    {
        _log ??= new CoreholdLog(options.LogPath);
        _native ??= new CoreholdNativeLibraries(options, Diagnostic);
        _uiManager ??= new CoreholdImGuiManager(options, Diagnostic);
        StartHost(); // Host instances cannot be restarted after StopAsync.
        _uiManager.Attach(_host!);
        if (options.Graphics != CoreholdGraphicsApi.None)
        {
            if (_graphics is null)
            {
                _graphics = new CoreholdGraphicsSession(options, _uiManager, Hooks, Diagnostic);
                _graphics.Start();
            }
            else _graphics.Resume(_host!);
        }
        Diagnostic($"Resumed Host with {_host!.Mods.Count} Mod(s).", null);
    }

    private sealed class PlatformServices(CoreholdSession session) : IServiceProvider
    {
        public object? GetService(Type type) => type == typeof(INativeHookFactory) ? session.Hooks : session._unity?.GetService(type);
    }
}
