using Android.Content;
using Android.Util;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Android.Manager;

internal sealed record LogEntry(DateTime Time, string Message, bool IsError);

internal sealed class ModManagement(Context context, Func<Task<Uri?>> pickFile, IServiceProvider applicationServices)
    : IAndroidManager
{
    public IAndroidManagerPanel CreatePanel(float density) => new ModManagerPanel(this, density);

    private readonly DirectoryModSource _source = new(Path.Combine(context.FilesDir!.AbsolutePath!, "mods"));
    private readonly ISharedPreferences _preferences = context.GetSharedPreferences("mod-manager", FileCreationMode.Private)!;
    private readonly object _logLock = new();
    private LogEntry[] _log = [];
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
    public float ScrollbarWidth { get; set; } = 16;
    public float GrabSize { get; set; } = 20;
    public IReadOnlyList<LogEntry> Messages => Volatile.Read(ref _log);

    public void Initialize() => Run(async () =>
    {
        _disabled = new HashSet<string>(_preferences.GetStringSet("disabled", Array.Empty<string>())!,
            StringComparer.Ordinal);
        UiScale = Math.Clamp(_preferences.GetFloat("ui-scale", 1), 0.85f, 1.5f);
        ScrollbarWidth = Math.Clamp(_preferences.GetFloat("scrollbar-width", 16), 12, 28);
        GrabSize = Math.Clamp(_preferences.GetFloat("grab-size", 20), 16, 36);
        await StartHost();
    });

    public void Start() => Run(StartHost);
    public void Stop() => Run(StopHost);
    public void Rescan() => Run(async () =>
    {
        await Scan();
        await ReloadIfActive();
    });

    public void Import() => Run(async () =>
    {
        var uri = await pickFile();
        if (uri is null || _closing) return;
        var name = await Task.Run(() => ModPackageImport.Install(context.ContentResolver!, uri, DirectoryPath));
        AddLog($"Installed {name}");
        await Scan();
        await ReloadIfActive();
        Status = $"Installed {name}";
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
        using var edit = _preferences.Edit()!;
        edit.PutStringSet("disabled", disabled);
        if (!await Task.Run(edit.Commit))
            throw new IOException("Could not save the Mod selection.");
        _disabled = disabled;
        await ReloadIfActive();
    });

    public void SaveSettings() => Run(async () =>
    {
        using var edit = _preferences.Edit()!;
        edit.PutFloat("ui-scale", UiScale);
        edit.PutFloat("scrollbar-width", ScrollbarWidth);
        edit.PutFloat("grab-size", GrabSize);
        if (!await Task.Run(edit.Commit))
            throw new IOException("Could not save the interface settings.");
        Status = "Settings saved";
        AddLog(Status);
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
        var host = AndroidHostServices.CreateBuilderWithModSource(context, selection, applicationServices)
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
        Log.WriteLine(error is null ? LogPriority.Info : LogPriority.Error, ManagerFactory.LogTag,
            error is null ? message : $"{message}: {error}");
        if (error is not null) message += ": " + error.GetBaseException().Message;
        var entry = new LogEntry(DateTime.Now, message, error is not null);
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
