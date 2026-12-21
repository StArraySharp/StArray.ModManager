using System.Reflection;
using System.Runtime.Loader;

namespace StArray.ModManager.Loading;

internal sealed class ModLoadContext(string entryPath, IReadOnlyDictionary<string, Assembly> shared,
    Action<string, Exception?>? diagnostic = null, string? nativeLibraryCacheDirectory = null)
    : AssemblyLoadContext($"Mod:{Path.GetFileNameWithoutExtension(entryPath)}:{Guid.NewGuid():N}", isCollectible: true)
{
    private static readonly IReadOnlyDictionary<string, AssemblyName> Frameworks = FindFrameworks();
    private readonly AssemblyDependencyResolver? _resolver = CreateResolver(entryPath, diagnostic);

    private static AssemblyDependencyResolver? CreateResolver(string entryPath, Action<string, Exception?>? diagnostic)
    {
        // The mobile hosts initialize CoreCLR directly, without desktop hostpolicy.
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()) return null;
        try { return new AssemblyDependencyResolver(entryPath); }
        catch (InvalidOperationException error) when (error.Message.Contains(
            "Hostpolicy must be initialized and corehost_main must have been called before calling corehost_resolve_component_dependencies",
            StringComparison.Ordinal))
        {
            // Legacy native hosts (including Corehold) call coreclr_initialize directly, so
            // hostpolicy's component resolver is unavailable. Keep the isolated adjacent-file
            // path below; do not swallow malformed deps.json or other resolution failures.
            try { diagnostic?.Invoke($"Hostpolicy is unavailable for {entryPath}; using package-local dependencies and explicit shared contracts.", null); }
            catch { /* Diagnostics must not prevent loading. */ }
            return null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is { } name && shared.TryGetValue(name, out var contract))
        {
            if (!Matches(assemblyName, contract.GetName(), exactVersion: true))
                throw new FileLoadException($"Incompatible shared contract: {assemblyName}");
            return contract;
        }
        if (assemblyName.Name is { } frameworkName && Frameworks.TryGetValue(frameworkName, out var framework))
        {
            if (!Matches(assemblyName, framework, exactVersion: false))
                throw new FileLoadException($"Incompatible runtime framework reference: {assemblyName}");
            return Default.LoadFromAssemblyName(framework);
        }
        var path = _resolver?.ResolveAssemblyToPath(assemblyName);
        if (path is not null)
        {
            if (!Matches(assemblyName, AssemblyName.GetAssemblyName(path), exactVersion: false))
                throw new FileLoadException($"Incompatible private Mod dependency: {assemblyName}");
            return LoadFromAssemblyPath(path);
        }
        // Legacy Mods are often distributed without a deps.json; probe only their own package.
        if (assemblyName.Name is { } privateName && privateName.IndexOfAny(['/', '\\']) < 0)
        {
            var adjacent = Path.Combine(Path.GetDirectoryName(entryPath)!, privateName + ".dll");
            if (File.Exists(adjacent) && Matches(assemblyName, AssemblyName.GetAssemblyName(adjacent), exactVersion: false))
                return LoadFromAssemblyPath(adjacent);
        }
        // A private DLL named System.Something is not implicitly a trusted framework assembly.
        throw new FileNotFoundException($"Private Mod dependency was not found: {assemblyName}");
    }

    private static bool Matches(AssemblyName requested, AssemblyName actual, bool exactVersion) =>
        string.Equals(requested.Name, actual.Name, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(requested.CultureName ?? "", actual.CultureName ?? "", StringComparison.OrdinalIgnoreCase) &&
        (requested.GetPublicKeyToken() ?? []).AsSpan().SequenceEqual(actual.GetPublicKeyToken() ?? []) &&
        (requested.Version is null || (exactVersion ? requested.Version == actual.Version : actual.Version >= requested.Version));

    private static IReadOnlyDictionary<string, AssemblyName> FindFrameworks()
    {
        // TPA also contains application dependencies. Only assemblies in the runtime directory
        // with official framework identities qualify; a System.* filename alone is insufficient.
        var result = new Dictionary<string, AssemblyName>(StringComparer.OrdinalIgnoreCase);
        string[] tokens = ["7CEC85D7BEA7798E", "B03F5F7F11D50A3A", "B77A5C561934E089", "CC7B13FFCD2DDD51"];
        bool IsFramework(AssemblyName name) => tokens.Contains(Convert.ToHexString(name.GetPublicKeyToken() ?? []), StringComparer.Ordinal);
        var runtimeDirectory = Path.GetFullPath(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (var path in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!comparer.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd(Path.DirectorySeparatorChar), runtimeDirectory.TrimEnd(Path.DirectorySeparatorChar))) continue;
            if (OperatingSystem.IsAndroid() && !File.Exists(path)) continue;
            try
            {
                var name = AssemblyName.GetAssemblyName(path);
                if (IsFramework(name)) result[name.Name!] = name;
            }
            catch (BadImageFormatException)
            {
                // The runtime directory also contains native host components such as
                // hostpolicy.dll and coreclr.dll. They have no managed metadata.
            }
            catch (FileLoadException)
            {
                // Ignore runtime files that cannot be inspected as managed assemblies.
            }
        }
        // Runtimes without TPA (for example a bundled Android host) can still expose their
        // already-loaded framework contracts; no arbitrary host-private assembly is admitted.
        foreach (var assembly in Default.Assemblies)
        {
            var name = assembly.GetName();
            if (IsFramework(name)) result.TryAdd(name.Name!, name);
        }
        return result;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        if (ModNativeLibraries.TryAcquireMapped(unmanagedDllName, out var handle)) return handle;

        var path = ModNativeLibraries.Find(unmanagedDllName, Path.GetDirectoryName(entryPath)!)
            ?? _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? 0 : LoadUnmanagedDllFromPath(ModNativeLibraries.Prepare(path, nativeLibraryCacheDirectory));
    }
}
