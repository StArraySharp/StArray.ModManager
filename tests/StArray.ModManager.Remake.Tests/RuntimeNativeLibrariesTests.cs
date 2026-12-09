using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using StArray.ModManager.Backend.Common.Native;

namespace StArray.ModManager.Remake.Tests;

public sealed class RuntimeNativeLibrariesTests
{
    [Test]
    public void RidUsesOperatingSystemAndArchitectureNames()
    {
        Assert.That(RuntimeNativeLibraries.Rid, Does.Match(@"^(win|linux|osx|android|unknown)-[a-z0-9]+$"));
    }

    [Test]
    public void EnumerateDirectoriesCombinesRidNativeAndSkipsEmptyAndDuplicates()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "manager"));
        var directories = RuntimeNativeLibraries.EnumerateDirectories(null, "", root, root).ToArray();

        Assert.That(directories, Has.Length.EqualTo(1));
        Assert.That(directories[0], Is.EqualTo(Path.Combine(root, "runtimes", RuntimeNativeLibraries.Rid, "native")));
    }

    [Test]
    public void TryResolveReturnsFalseForMissingOrInvalidNativeFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "manager-" + Guid.NewGuid().ToString("N"));
        var nativeDirectory = Path.Combine(root, "runtimes", RuntimeNativeLibraries.Rid, "native");
        Directory.CreateDirectory(nativeDirectory);
        string fileName = OperatingSystem.IsWindows() ? "broken.dll"
            : OperatingSystem.IsMacOS() ? "libbroken.dylib" : "libbroken.so";
        File.WriteAllText(Path.Combine(nativeDirectory, fileName), "not a native library");
        try
        {
            Assert.That(RuntimeNativeLibraries.TryResolve("missing", out var missing, root), Is.False);
            Assert.That(missing, Is.EqualTo(nint.Zero));
            Assert.That(RuntimeNativeLibraries.TryResolve("broken", out var broken, root), Is.False);
            Assert.That(broken, Is.EqualTo(nint.Zero));
            Assert.That(RuntimeNativeLibraries.TryResolve("../outside", out _, root), Is.False);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Test]
    public void RegistrationParticipatesInTheAssemblyCallbackChain()
    {
        var assembly = NewAssembly();
        using var nativeSearch = RuntimeNativeLibraries.Register(assembly, [Path.GetTempPath()], priority: 10);
        using var fallback = NativeLibraryResolver.Register(assembly,
            (in NativeLibraryRequest request) => request.LibraryName == "fallback" ? 123 : 0);

        Assert.That(NativeLibraryResolver.Resolve("fallback", assembly, null), Is.EqualTo((nint)123));
        Assert.That(NativeLibraryResolver.Resolve("missing", assembly, null), Is.EqualTo(nint.Zero));
    }

    [Test]
    public void TryResolveLoadsANativeLibraryFromTheRidDirectory()
    {
        string source = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "version.dll")
            : Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(),
                OperatingSystem.IsMacOS() ? "libSystem.Native.dylib" : "libSystem.Native.so");
        string fileName = OperatingSystem.IsWindows() ? "remake_runtime_probe.dll"
            : OperatingSystem.IsMacOS() ? "libremake_runtime_probe.dylib" : "libremake_runtime_probe.so";
        string symbol = OperatingSystem.IsWindows() ? "GetFileVersionInfoSizeW" : "SystemNative_GetPid";
        var root = Path.Combine(Path.GetTempPath(), "manager-" + Guid.NewGuid().ToString("N"));
        var nativeDirectory = Path.Combine(root, "runtimes", RuntimeNativeLibraries.Rid, "native");
        Directory.CreateDirectory(nativeDirectory);
        nint handle = 0;
        try
        {
            File.Copy(source, Path.Combine(nativeDirectory, fileName));
            Assert.That(RuntimeNativeLibraries.TryResolve("remake_runtime_probe", out handle, root), Is.True);
            Assert.That(NativeLibrary.GetExport(handle, symbol), Is.Not.EqualTo(nint.Zero));
        }
        finally
        {
            if (handle != 0) NativeLibrary.Free(handle);
            Directory.Delete(root, recursive: true);
        }
    }

    private static Assembly NewAssembly()
    {
        var context = new AssemblyLoadContext($"RuntimeNativeLibraries{Guid.NewGuid():N}", isCollectible: true);
        var assembly = context.LoadFromAssemblyPath(typeof(NativeLibraryResolver).Assembly.Location);
        context.Unload();
        return assembly;
    }
}
