using System.Reflection;
using System.Runtime.Loader;

namespace StArray.ModManager.Android.Aar;

// Keep the manager, its hooks and the Mod host together. Only platform assemblies and
// bindings (Mono.Android, Java.Interop, ImGui4NET, etc.) are shared with the APK.
internal sealed class ManagerLoadContext : AssemblyLoadContext
{
    private static readonly string[] Required =
    [
        "Seam", "StArray.ModManager", "StArray.ModManager.Backend.Common",
        "StArray.ModManager.ImGui", "StArray.ModManager.Android", "StArray.ModManager.Android.Manager"
    ];

    private readonly Dictionary<string, Assembly> _managed = new(StringComparer.OrdinalIgnoreCase);

    internal ManagerLoadContext(string directory) : base("SMM:" + directory)
    {
        foreach (var name in Required)
        {
            var path = Path.Combine(directory, name + ".dll");
            if (!File.Exists(path)) throw new FileNotFoundException($"Missing manager DLL: {path}", path);
            // Load the bytes into this context even when a DLL with the same identity is bundled.
            using var stream = File.OpenRead(path);
            var assembly = LoadFromStream(stream);
            if (assembly.GetName().Name != name || GetLoadContext(assembly) != this)
                throw new FileLoadException($"Incorrect manager assembly: {path}");
            _managed.Add(name, assembly);
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name!;
        if (_managed.TryGetValue(name, out var assembly)) return assembly;
        if (name.Equals("Seam", StringComparison.OrdinalIgnoreCase)
            || name.Equals("StArray.ModManager", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StArray.ModManager.", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException($"Manager dependency is not installed: {name}.dll");
        return null;
    }
}
