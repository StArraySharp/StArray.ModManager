using StArray.ModManager.Hosting;
using StArray.ModManager.ImGui;
using StArray.ModManager.Mods;

namespace StArray.ModManager.Windows.Bootstrap;

internal sealed class CoreholdImGuiManager : IImGuiModManager
{
    private readonly DirectoryModSource _source;
    private readonly List<ImGuiLogEntry> _messages = [];
    private readonly string _selectionPath;
    private readonly HashSet<string> _disabled;
    private readonly Action<string, Exception?> _diagnostic;
    private ModManagerHost? _host;

    internal CoreholdImGuiManager(CoreholdOptions options, Action<string, Exception?> diagnostic)
    {
        _source = new DirectoryModSource(options.ModDirectories[0]);
        _selectionPath = Path.Combine(options.DataDirectory, "corehold-disabled-mods.json");
        _disabled = LoadDisabled(_selectionPath);
        _diagnostic = diagnostic;
    }

    public string DirectoryPath => _source.DirectoryPath;
    public IReadOnlyList<ModCandidate> Packages { get; private set; } = [];
    public IReadOnlyList<ModSnapshot> Loaded => _host?.Mods ?? [];
    public HostState State => _host?.State ?? HostState.Stopped;
    public bool Busy => false;
    public string? Status { get; private set; }
    public bool StatusIsError { get; private set; }
    public float UiScale { get; set; } = 1;
    public float FontScale { get; set; } = 1;
    public float ScrollbarWidth { get; set; } = 16;
    public float GrabSize { get; set; } = 20;
    public IReadOnlyList<ImGuiLogEntry> Messages => _messages;

    public void Attach(ModManagerHost host)
    {
        _host = host;
        Rescan();
    }

    public void Start() => SetStatus("Corehold manages the active Host lifecycle.", false);
    public void Stop() => SetStatus("Use Corehold Shutdown to stop the Host.", false);

    public void Rescan()
    {
        try
        {
            var packages = new List<ModCandidate>();
            Task.Run(async () =>
            {
                await foreach (var package in _source.DiscoverAsync()) packages.Add(package);
            }).GetAwaiter().GetResult();
            Packages = packages;
            AddLog($"Discovered {Packages.Count} Mod entries");
        }
        catch (Exception error)
        {
            SetStatus(error.GetBaseException().Message, true);
            AddLog("Mod scan failed", error);
        }
    }

    public void Import() => SetStatus("Copy a Mod package into Corehold/mods, then press Scan.", false);
    public string Key(ModCandidate package) => Path.GetRelativePath(DirectoryPath, package.AssemblyPath);
    public bool IsEnabled(ModCandidate package) => !_disabled.Contains(Key(package));
    public void ClearStatus() => SetStatus(null, false);
    public bool DrawModSettings(string modId) => _host?.TryDrawModSettings(modId) == true;
    public void SaveModSettings(ModSnapshot mod) => AddLog($"Settings save requested for {mod.Name}");

    public void SetEnabled(ModCandidate package, bool enabled)
    {
        var key = Key(package);
        if (enabled) _disabled.Remove(key); else _disabled.Add(key);
        Directory.CreateDirectory(Path.GetDirectoryName(_selectionPath)!);
        File.WriteAllText(_selectionPath, System.Text.Json.JsonSerializer.Serialize(_disabled));
        SetStatus("Saved Mod selection. Restart Corehold to apply it.", false);
        AddLog($"Mod {(enabled ? "enabled" : "disabled")}: {key}");
    }

    public void ClearLog() => _messages.Clear();
    public void SaveSettings() => AddLog("Corehold UI settings are session-local.");
    public IModSource CreateSource() => new FilteredSource(_source, this);

    private static HashSet<string> LoadDisabled(string path)
    {
        try
        {
            if (File.Exists(path))
                return System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path)) ?? [];
        }
        catch { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class FilteredSource(DirectoryModSource source, CoreholdImGuiManager manager) : IModSource
    {
        public async IAsyncEnumerable<ModCandidate> DiscoverAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var package in source.DiscoverAsync(cancellationToken))
                if (manager.IsEnabled(package)) yield return package;
        }
    }

    private void SetStatus(string? status, bool error)
    {
        Status = status;
        StatusIsError = error;
    }

    private void AddLog(string message, Exception? error = null)
    {
        _diagnostic(message, error);
        _messages.Add(new ImGuiLogEntry(DateTime.Now,
            error is null ? message : $"{message}: {error.GetBaseException().Message}", error is not null));
        if (_messages.Count > 150) _messages.RemoveAt(0);
    }
}
