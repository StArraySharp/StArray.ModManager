using StArray.ModManager.Hosting;
using StArray.ModManager.ImGui;
using StArray.ModManager.Mods;

namespace StArray.ModManager.Mobile;

internal sealed partial class ModManagement : IAsyncDisposable, IImGuiModManager
{
    private readonly object _logLock = new();
    private ImGuiLogEntry[] _log = [];
    private ModManagerHost? _host;
    private Task? _operation;
    private bool _closing;
    private HashSet<string> _disabled = new(StringComparer.Ordinal);

    public string DirectoryPath => _source.DirectoryPath;
    public IReadOnlyList<ModCandidate> Packages { get; private set; } = [];
    public IReadOnlyList<ModSnapshot> Loaded => _host?.Mods ?? [];
    public HostState State => _host?.State ?? HostState.Stopped;
    public bool Busy { get; private set; }
    public string? Status { get; private set; }
    public bool StatusIsError { get; private set; }
    public float UiScale { get; set; } = 1;
    public float FontScale { get; set; } = 1;
    public float ScrollbarWidth { get; set; } = 16;
    public float GrabSize { get; set; } = 20;
    public IReadOnlyList<ImGuiLogEntry> Messages => Volatile.Read(ref _log);

    public void Start() => Run(StartHost);
    public void Stop() => Run(StopHost);
    public void Rescan() => Run(async () =>
    {
        await Scan();
        await ReloadIfActive();
    });

    public string Key(ModCandidate package) => Path.GetRelativePath(DirectoryPath, package.AssemblyPath);
    public bool IsEnabled(ModCandidate package) => !_disabled.Contains(Key(package));

    public void ClearStatus()
    {
        Status = null;
        StatusIsError = false;
    }

    public bool DrawModSettings(string modId)
    {
        if (Busy || _host is null) return false;
        try { return _host.TryDrawModSettings(modId); }
        catch (Exception error)
        {
            Status = error.GetBaseException().Message;
            StatusIsError = true;
            AddLog($"Could not draw settings for {modId}", error);
            return false;
        }
    }

    public void SaveModSettings(ModSnapshot mod) => Run(async () =>
    {
        var host = _host ?? throw new InvalidOperationException("The Mod host is stopped.");
        await Task.Run(() => host.SaveModSettingsAsync(mod.Id));
        Status = $"Saved settings for {mod.Name}";
        AddLog(Status);
    });

    public void SetEnabled(ModCandidate package, bool enabled) => Run(async () =>
    {
        var disabled = new HashSet<string>(_disabled, StringComparer.Ordinal);
        var key = Key(package);
        if (enabled) disabled.Remove(key);
        else disabled.Add(key);
        await StoreSelection(disabled);
        _disabled = disabled;
        await ReloadIfActive();
    });

    public void ClearLog()
    {
        lock (_logLock) Volatile.Write(ref _log, []);
    }

    private async Task Scan()
    {
        Packages = await Task.Run(async () =>
        {
            var packages = new List<ModCandidate>();
            await foreach (var package in _source.DiscoverAsync())
                packages.Add(package);
            return packages.ToArray();
        });
        AddLog($"Discovered {Packages.Count} Mod entries");
    }

    private async Task ReloadIfActive()
    {
        if (State is HostState.Running or HostState.Faulted)
            await StartHost(scan: false);
    }

    private Task StartHost() => StartHost(scan: true);

    private async Task StartHost(bool scan)
    {
        if (scan) await Scan();
        await StopHost();
        if (_closing) return;
        var selection = new SelectedPackages(Packages.Where(IsEnabled).ToArray());
        var host = CreateBuilder(selection)
            .ShareAssembly(typeof(ImGui4NET.ImGui).Assembly)
            .UseDiagnostics(AddLog)
            .Build();
        _host = host;
        await Task.Run(() => host.StartAsync());
        AddLog($"Host started with {host.Mods.Count} loaded Mods");
    }

    private async Task StopHost()
    {
        if (_host is not { } host) return;
        await Task.Run(async () => await host.DisposeAsync());
        _host = null;
        AddLog("Host stopped");
    }

    private void Run(Func<Task> action)
    {
        if (_closing || Busy) return;
        Busy = true;
        ClearStatus();
        _operation = Complete(action);
    }

    private async Task Complete(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error)
        {
            Status = error.GetBaseException().Message;
            StatusIsError = true;
            AddLog("Operation failed", error);
        }
        finally { Busy = false; }
    }

    private void AddLog(string message, Exception? error = null)
    {
        WriteLog(message, error);
        if (error is not null) message += ": " + error.GetBaseException().Message;
        var entry = new ImGuiLogEntry(DateTime.Now, message, error is not null);
        lock (_logLock)
            Volatile.Write(ref _log, [.. _log.TakeLast(149), entry]);
    }

    public async ValueTask DisposeAsync()
    {
        _closing = true;
        if (_operation is not null) await _operation;
        await StopHost();
    }

    private sealed class SelectedPackages(ModCandidate[] selected) : IModSource
    {
        public IAsyncEnumerable<ModCandidate> DiscoverAsync(CancellationToken cancellationToken = default) =>
            selected.ToAsyncEnumerable();
    }
}
