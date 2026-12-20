using System.Reflection;
using System.Runtime.InteropServices;

namespace StArray.ModManager.Backend.Common.Native;

/// <summary>Searches NuGet-style <c>runtimes/&lt;rid&gt;/native</c> directories for native imports.</summary>
public static class RuntimeNativeLibraries
{
    public static string Rid { get; } = BuildRid();

    /// <summary>
    /// Registers a scoped search callback for one importing assembly. Other callbacks registered
    /// for that assembly still run when this search does not find the requested library.
    /// </summary>
    public static IDisposable Register(Assembly assembly, IEnumerable<string?> baseDirectories,
        int priority = 0, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(baseDirectories);
        // Resolve relative roots when the callback is registered, not after the host changes cwd.
        var directories = baseDirectories.Select(directory =>
            string.IsNullOrWhiteSpace(directory) ? null : Path.GetFullPath(directory)).ToArray();
        return NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
            Resolve(request.LibraryName, directories),
            priority, onError);
    }

    /// <summary>Returns an owned loader reference, or zero when no candidate can be loaded.</summary>
    public static nint Resolve(string libraryName, params string?[] baseDirectories)
        => TryResolve(libraryName, out var handle, baseDirectories) ? handle : 0;

    /// <summary>
    /// Returns an owned loader reference on success. A reference cached by a CLR P/Invoke must
    /// remain loaded for the lifetime of that binding; disposing a registration does not free it.
    /// </summary>
    public static bool TryResolve(string libraryName, out nint handle, params string?[] baseDirectories)
    {
        handle = 0;
        if (string.IsNullOrWhiteSpace(libraryName) || Path.IsPathRooted(libraryName) ||
            libraryName.Contains('/') || libraryName.Contains('\\')) return false;

        foreach (var directory in EnumerateDirectories(baseDirectories))
        foreach (var fileName in CandidateFileNames(libraryName))
        {
            var path = Path.Combine(directory, fileName);
            if (!File.Exists(path)) continue;
            try
            {
                handle = NativeLibrary.Load(path);
                return true;
            }
            catch (DllNotFoundException) { }
            catch (BadImageFormatException) { }
            catch (FileLoadException) { }
        }

        return false;
    }

    public static IEnumerable<string> EnumerateDirectories(params string?[] baseDirectories)
    {
        ArgumentNullException.ThrowIfNull(baseDirectories);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        foreach (var baseDirectory in baseDirectories)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory)) continue;
            var directory = Path.GetFullPath(Path.Combine(baseDirectory, "runtimes", Rid, "native"));
            if (seen.Add(directory)) yield return directory;
        }
    }

    internal static IEnumerable<string> CandidateFileNames(string libraryName)
    {
        yield return libraryName;

        if (OperatingSystem.IsWindows())
        {
            if (!libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                yield return libraryName + ".dll";
        }
        else if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
        {
            if (!libraryName.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
            {
                yield return "lib" + libraryName + ".dylib";
                yield return libraryName + ".dylib";
            }
        }
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
        {
            if (!libraryName.EndsWith(".so", StringComparison.OrdinalIgnoreCase))
            {
                yield return "lib" + libraryName + ".so";
                yield return libraryName + ".so";
            }
        }
    }

    private static string BuildRid()
    {
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };

        var operatingSystem = OperatingSystem.IsWindows() ? "win"
            : OperatingSystem.IsAndroid() ? "android"
            : OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst() ? "ios"
            : OperatingSystem.IsMacOS() ? "osx"
            : OperatingSystem.IsLinux() ? "linux"
            : "unknown";
        return $"{operatingSystem}-{architecture}";
    }
}
