using StArray.ModManager.Hosting;

namespace StArray.ModManager.ImGui;

internal sealed class LoadedModIndex
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, ModSnapshot> _entries = new(Paths);
    private readonly Dictionary<string, ModSnapshot?> _directories = new(Paths);

    internal LoadedModIndex(IEnumerable<ModSnapshot> mods)
    {
        foreach (var mod in mods)
        {
            if (mod.AssemblyPath is { } path)
                _entries[Path.GetFullPath(path)] = mod;

            // Directory fallback is only meaningful for a single pathless snapshot.
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mod.Directory));
            if (!_directories.TryAdd(directory, mod.AssemblyPath is null ? mod : null))
                _directories[directory] = null;
        }
    }

    internal ModSnapshot? Find(string assemblyPath)
    {
        var path = Path.GetFullPath(assemblyPath);
        return _entries.TryGetValue(path, out var mod) ? mod :
            _directories.GetValueOrDefault(Path.GetDirectoryName(path)!);
    }
}
