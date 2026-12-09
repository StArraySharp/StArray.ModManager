using System.Reflection;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Mods;
using StArray.ModManager.Runtime;

namespace StArray.ModManager.Hosting;

public sealed class ModManagerHostBuilder
{
    private readonly string _baseDirectory;
    private readonly List<IModSource> _sources = [];
    private readonly List<IModPlugin> _plugins = [];
    private readonly Dictionary<string, Assembly> _shared = new(StringComparer.OrdinalIgnoreCase);
    private string _dataDirectory;
    private string? _installDirectory;
    private string? _nativeLibraryCacheDirectory;
    private IServiceProvider _services = EmptyServices.Instance;
    private Action<string, Exception?>? _diagnostics;

    public ModManagerHostBuilder(string baseDirectory)
    {
        _baseDirectory = Path.GetFullPath(baseDirectory);
        _dataDirectory = Path.Combine(_baseDirectory, "ModData");
        ShareAssembly(typeof(IModPlugin).Assembly);
        ShareAssembly(typeof(INativeHookFactory).Assembly);
        ShareAssembly(typeof(SeamHook).Assembly);
    }

    public ModManagerHostBuilder AddModDirectory(string path, int maxDepth = 1) =>
        AddModSource(new DirectoryModSource(Path.GetFullPath(path, _baseDirectory), maxDepth));

    public ModManagerHostBuilder AddModSource(IModSource source)
    { ArgumentNullException.ThrowIfNull(source); _sources.Add(source); return this; }

    public ModManagerHostBuilder AddPlugin(IModPlugin plugin)
    { ArgumentNullException.ThrowIfNull(plugin); _plugins.Add(plugin); return this; }

    public ModManagerHostBuilder UseModDataDirectory(string path)
    { _dataDirectory = Path.GetFullPath(path, _baseDirectory); return this; }

    /// <summary>Reserved install destination; discovery directories are never implicitly writable.</summary>
    public ModManagerHostBuilder UseModInstallDirectory(string path)
    { _installDirectory = Path.GetFullPath(path, _baseDirectory); return this; }

    /// <summary>App-private cache used to load Mod native libraries on Android.</summary>
    public ModManagerHostBuilder UseNativeLibraryCacheDirectory(string path)
    { _nativeLibraryCacheDirectory = Path.GetFullPath(path, _baseDirectory); return this; }

    /// <summary>Services remain owned by the integrating application.</summary>
    public ModManagerHostBuilder UseServices(IServiceProvider services)
    { ArgumentNullException.ThrowIfNull(services); _services = services; return this; }

    public ModManagerHostBuilder UseDiagnostics(Action<string, Exception?> diagnostics)
    { _diagnostics = diagnostics; return this; }

    public ModManagerHostBuilder ShareAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var name = assembly.GetName().Name!;
        if (_shared.TryGetValue(name, out var previous) && previous != assembly)
            throw new InvalidOperationException($"Conflicting shared assembly: {name}");
        _shared[name] = assembly;
        return this;
    }

    public ModManagerHost Build() => new(_sources.ToArray(), _plugins.ToArray(),
        new Dictionary<string, Assembly>(_shared, StringComparer.OrdinalIgnoreCase),
        _dataDirectory, _installDirectory, _services, _diagnostics, _nativeLibraryCacheDirectory);

    private sealed class EmptyServices : IServiceProvider
    {
        internal static readonly EmptyServices Instance = new();
        public object? GetService(Type serviceType) => null;
    }
}
