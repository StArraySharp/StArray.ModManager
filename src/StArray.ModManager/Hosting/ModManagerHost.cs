using System.Reflection;
using StArray.ModManager.Lifetimes;
using StArray.ModManager.Loading;
using StArray.ModManager.Mods;
using StArray.ModManager.Runtime;

namespace StArray.ModManager.Hosting;

public enum HostState { Created, Starting, Running, Stopping, Stopped, Faulted, Disposed }
public sealed record ModSnapshot(string Id, string Name, string Version, string Directory)
{
    /// <summary>The absolute path of a discovered entry. In-process plugins have no entry path.</summary>
    public string? AssemblyPath { get; init; }
    public bool HasSettings { get; init; }
    public bool CanSaveSettings { get; init; }
}

/// <summary>Embeddable and headless by default. Never takes ownership of the process or console.</summary>
public sealed class ModManagerHost : IAsyncDisposable
{
    private static ModManagerHost? _active;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IModSource[] _sources;
    private readonly IModPlugin[] _plugins;
    private readonly IReadOnlyDictionary<string, Assembly> _shared;
    private readonly string _dataDirectory;
    private readonly string? _nativeLibraryCacheDirectory;
    private readonly IServiceProvider _services;
    private readonly Action<string, Exception?>? _diagnostics;
    private readonly List<LoadedMod> _loaded = [];
    private readonly List<LoadedMod> _started = [];
    private IReadOnlyList<ModSnapshot> _snapshot = Array.Empty<ModSnapshot>();
    private int _state;

    internal ModManagerHost(IModSource[] sources, IModPlugin[] plugins, IReadOnlyDictionary<string, Assembly> shared,
        string dataDirectory, string? installDirectory, IServiceProvider services, Action<string, Exception?>? diagnostics,
        string? nativeLibraryCacheDirectory)
    {
        _sources = sources; _plugins = plugins; _shared = shared; _dataDirectory = dataDirectory;
        InstallDirectory = installDirectory; _services = services; _diagnostics = diagnostics;
        _nativeLibraryCacheDirectory = nativeLibraryCacheDirectory;
    }

    public static ModManagerHostBuilder CreateBuilder(string? baseDirectory = null) =>
        new(baseDirectory ?? AppContext.BaseDirectory);
    public HostState State => (HostState)Volatile.Read(ref _state);
    public IReadOnlyList<ModSnapshot> Mods => Volatile.Read(ref _snapshot);
    public string? InstallDirectory { get; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State != HostState.Created) throw new InvalidOperationException($"Cannot start Host in {State}.");
            if (Interlocked.CompareExchange(ref _active, this, null) is not null)
                throw new InvalidOperationException("Only one active ModManager Host is currently supported per process.");
            SetState(HostState.Starting);
            try
            {
                foreach (var plugin in _plugins)
                    _loaded.Add(CreateLoaded(plugin, AppContext.BaseDirectory, null));
                var paths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                foreach (var source in _sources)
                    await foreach (var candidate in source.DiscoverAsync(cancellationToken).ConfigureAwait(false))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var path = Path.GetFullPath(candidate.AssemblyPath);
                        if (!paths.Add(path)) continue;
                        _loaded.Add(Load(candidate with { AssemblyPath = path }));
                    }
                // Keep _started a prefix of _loaded, even when startup fails midway.
                var ordered = SortDependencies(_loaded, cancellationToken);
                _loaded.Clear();
                _loaded.AddRange(ordered);
                foreach (var mod in _loaded)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    RestoreSettings(mod);
                    // Enroll before OnLoad so partial initialization is also unwound.
                    _started.Add(mod);
                    if (mod.Plugin is IContextualModPlugin contextual) contextual.OnLoad(mod.Context);
                    else mod.Plugin.OnLoad();
                }
                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _snapshot, Array.AsReadOnly(_started.Select(m => m.Snapshot).ToArray()));
                SetState(HostState.Running);
            }
            catch (Exception startError)
            {
                var errors = Cleanup();
                SetState(HostState.Faulted);
                if (_loaded.Count == 0) Interlocked.CompareExchange(ref _active, null, this);
                if (errors.Count != 0) throw new AggregateException("Host startup and cleanup failed.", [startError, ..errors]);
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is HostState.Disposed or HostState.Stopped) return;
            SetState(HostState.Stopping);
            // Once shutdown starts, finish ownership cleanup even if cancellation is requested.
            var errors = Cleanup();
            if (_loaded.Count == 0)
            {
                Interlocked.CompareExchange(ref _active, null, this);
                SetState(HostState.Stopped);
            }
            else SetState(HostState.Faulted);
            if (errors.Count != 0) throw new AggregateException("Mod shutdown failed.", errors);
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        SetState(HostState.Disposed);
    }

    /// <summary>Draw on the caller's ImGui thread. Skip while the host is changing state or saving.</summary>
    public bool TryDrawModSettings(string modId)
    {
        if (!_gate.Wait(0)) return false;
        try
        {
            if (State != HostState.Running ||
                _started.Find(mod => mod.Snapshot.Id == modId)?.Plugin is not IModSettings settings)
                return false;
            settings.OnGui();
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task SaveModSettingsAsync(string modId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var mod = _started.Find(mod => mod.Snapshot.Id == modId);
            if (State != HostState.Running || mod?.Plugin is not IPersistentModSettings settings)
                throw new InvalidOperationException($"Mod {modId} does not have an active settings writer.");

            var directory = mod.Context.DataDirectory;
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, $"settings.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                    settings.SaveSettings(stream);
                File.Move(temporary, Path.Combine(directory, "settings.json"), overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        finally { _gate.Release(); }
    }

    private void RestoreSettings(LoadedMod mod)
    {
        if (mod.Plugin is not IPersistentModSettings settings) return;
        try
        {
            var path = Path.Combine(mod.Context.DataDirectory, "settings.json");
            if (!File.Exists(path) && mod.Snapshot.AssemblyPath is not null)
                path = Path.Combine(mod.Context.ModDirectory, "settings.json");
            if (!File.Exists(path)) return;
            using var stream = File.OpenRead(path);
            settings.LoadSettings(stream);
        }
        catch (Exception error)
        {
            try { _diagnostics?.Invoke($"Could not load settings for {mod.Snapshot.Id}.", error); }
            catch { /* Diagnostics must not prevent loading. */ }
        }
    }

    private LoadedMod Load(ModCandidate candidate)
    {
        var context = new ModLoadContext(candidate.AssemblyPath, _shared, _diagnostics, _nativeLibraryCacheDirectory);
        try
        {
            var assembly = context.LoadFromAssemblyPath(candidate.AssemblyPath);
            var entryType = candidate.EntryType is null
                ? assembly.GetCustomAttribute<ModEntryPointAttribute>()?.PluginType
                : assembly.GetType(candidate.EntryType, throwOnError: true);
            if (entryType is null || !typeof(IModPlugin).IsAssignableFrom(entryType) || entryType.IsAbstract)
                throw new InvalidDataException($"No valid IModPlugin entry in {candidate.AssemblyPath}");
            var plugin = (IModPlugin)(Activator.CreateInstance(entryType) ?? throw new InvalidDataException("No Mod instance."));
            if (candidate.ExpectedId is not null && candidate.ExpectedId != plugin.Id)
                throw new InvalidDataException($"Manifest ID {candidate.ExpectedId} differs from plugin ID {plugin.Id}.");
            return CreateLoaded(plugin, Path.GetDirectoryName(candidate.AssemblyPath)!, context, candidate.AssemblyPath);
        }
        catch { context.Unload(); throw; }
    }

    private LoadedMod CreateLoaded(IModPlugin plugin, string directory, ModLoadContext? loadContext,
        string? assemblyPath = null)
    {
        if (string.IsNullOrWhiteSpace(plugin.Id)) throw new InvalidDataException("Mod ID cannot be empty.");
        // IDs are logical identifiers, not user-controlled paths.
        var safeId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(plugin.Id)));
        var context = new ModContext(directory, Path.Combine(_dataDirectory, safeId), _services, _nativeLibraryCacheDirectory);
        return new(plugin, context, loadContext,
            new ModSnapshot(plugin.Id, plugin.Name, plugin.Version, directory)
            {
                AssemblyPath = assemblyPath,
                HasSettings = plugin is IModSettings,
                CanSaveSettings = plugin is IPersistentModSettings
            },
            plugin.Dependencies?.ToArray() ?? throw new InvalidDataException($"Mod {plugin.Id} has a null dependency list."));
    }

    private static IReadOnlyList<LoadedMod> SortDependencies(List<LoadedMod> mods, CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, LoadedMod>(StringComparer.Ordinal);
        foreach (var mod in mods)
            if (!byId.TryAdd(mod.Snapshot.Id, mod)) throw new InvalidDataException($"Duplicate Mod ID: {mod.Snapshot.Id}");
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<LoadedMod>();
        // A deep dependency chain must not consume the process call stack.
        var stack = new Stack<(LoadedMod Mod, int Next)>();
        foreach (var root in mods.OrderBy(m => m.Snapshot.Id, StringComparer.Ordinal))
        {
            stack.Push((root, 0));
            while (stack.TryPop(out var frame))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (mod, next) = frame;
                var id = mod.Snapshot.Id;
                if (visited.Contains(id)) continue;
                if (next == 0 && !visiting.Add(id))
                    throw new InvalidDataException($"Cyclic Mod dependency at {id}");
                if (next == mod.Dependencies.Count)
                {
                    visiting.Remove(id);
                    visited.Add(id);
                    result.Add(mod);
                    continue;
                }
                var dependency = mod.Dependencies[next];
                if (string.IsNullOrWhiteSpace(dependency) || !byId.TryGetValue(dependency, out var target))
                    throw new InvalidDataException($"{id} requires missing Mod {dependency}");
                stack.Push((mod, next + 1));
                stack.Push((target, 0));
            }
        }
        return result;
    }

    private List<Exception> Cleanup()
    {
        var errors = new List<Exception>();
        // Retain a failed dependent and all of its dependencies for a later StopAsync retry.
        while (_loaded.Count > 0)
        {
            var mod = _loaded[^1];
            bool started = _started.Count == _loaded.Count;
            try { mod.Context.Quiesce(); }
            catch (Exception error) { errors.Add(error); break; }
            if (started && !mod.UnloadAttempted)
            {
                mod.UnloadAttempted = true;
                try { mod.Plugin.OnUnload(); } catch (Exception error) { errors.Add(error); }
            }
            try { mod.Context.Dispose(); }
            catch (Exception error) { errors.Add(error); break; }
            try { mod.LoadContext?.Unload(); }
            catch (Exception error) { errors.Add(error); break; }
            if (started) _started.RemoveAt(_started.Count - 1);
            _loaded.RemoveAt(_loaded.Count - 1);
        }
        Volatile.Write(ref _snapshot, Array.AsReadOnly(_loaded.Select(m => m.Snapshot).ToArray()));
        foreach (var error in errors)
            try { _diagnostics?.Invoke("Mod cleanup failed.", error); } catch { }
        return errors;
    }

    private void SetState(HostState state) => Volatile.Write(ref _state, (int)state);
    private sealed class LoadedMod(IModPlugin plugin, ModContext context, ModLoadContext? loadContext,
        ModSnapshot snapshot, string[] dependencies)
    {
        internal IModPlugin Plugin => plugin;
        internal ModContext Context => context;
        internal ModLoadContext? LoadContext => loadContext;
        internal ModSnapshot Snapshot => snapshot;
        internal IReadOnlyList<string> Dependencies => dependencies;
        internal bool UnloadAttempted;
    }
    private sealed class ModContext(string directory, string dataDirectory, IServiceProvider services,
        string? nativeLibraryCacheDirectory) : IModContext, IModNativeLibraryContext, IDisposable
    {
        private readonly ResourceScope _scope = new();
        public string ModDirectory => directory;
        public string DataDirectory => dataDirectory;
        public IServiceProvider Services => services;
        public string? NativeLibraryCacheDirectory => nativeLibraryCacheDirectory;
        public T Own<T>(T resource) where T : IDisposable => _scope.Own(resource);
        internal void Quiesce() => _scope.Quiesce();
        public void Dispose() => _scope.Dispose();
    }
}
