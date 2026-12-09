using StArray.ModManager.Backend.Common.Native;
using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;
using StArray.ModManager.Backend.Unity.Interop;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>Compatibility facade for a single target Unity runtime. Never initializes or shuts down Mono/IL2CPP.</summary>
public static class RuntimeManager
{
    private static int _backend;
    public static RuntimeBackend Backend => (RuntimeBackend)Volatile.Read(ref _backend);
    public static bool IsAvailable => Backend != RuntimeBackend.None;
    public static bool IsMono => Backend == RuntimeBackend.Mono;
    public static bool IsIl2Cpp => Backend == RuntimeBackend.Il2Cpp;
    public static event Action<string, Exception?>? Diagnostic;

    public static void ReportDiagnostic(string message, Exception? error = null)
    {
        foreach (var callback in Diagnostic?.GetInvocationList() ?? [])
            try { ((Action<string, Exception?>)callback)(message, error); } catch { }
    }

    /// <summary>Changing backends invalidates borrowed objects. Do not change it while a backend session is active.</summary>
    public static void SetBackend(RuntimeBackend backend)
    {
        if (!Enum.IsDefined(backend)) throw new ArgumentOutOfRangeException(nameof(backend));
        Volatile.Write(ref _backend, (int)backend);
    }

    public static RuntimeBackend Detect() => Detect(RuntimeBackend.None);

    internal static RuntimeBackend Detect(RuntimeBackend preferred)
    {
        // .NET for Android itself may use Mono: require Unity's native engine first, and do
        // not treat libmonosgen-2.0.so / libmonodroid.so as a target Unity runtime.
        string[] engines = OperatingSystem.IsWindows() ? ["UnityPlayer.dll"] : ["libunity.so", "UnityPlayer.so"];
        if (!engines.Any(IsLoaded)) return RuntimeBackend.None;
        foreach (var (backend, candidates) in new[]
        {
            (RuntimeBackend.Il2Cpp, OperatingSystem.IsWindows() ? new[] { "GameAssembly.dll" } : ["libil2cpp.so", "GameAssembly.so"]),
            (RuntimeBackend.Mono, OperatingSystem.IsWindows() ? new[] { "mono-2.0-bdwgc.dll", "mono-2.0-sgen.dll" } : ["libmonobdwgc-2.0.so", "libmono.so", "libmono-2.0.so.1"])
        })
        {
            if (preferred != RuntimeBackend.None && preferred != backend) continue;
            foreach (var candidate in candidates)
            {
                if (!IsLoaded(candidate)) continue;
                UnityNativeLibraries.Configure(backend, candidate);
                SetBackend(backend);
                return backend;
            }
        }
        return RuntimeBackend.None;
    }

    private static bool IsLoaded(string path)
    {
        if (!LoadedNativeLibrary.TryAcquire(path, out var handle)) return false;
        LoadedNativeLibrary.Release(handle);
        return true;
    }

    public static IAppDomain? GetDomain() => Backend switch
    {
        RuntimeBackend.Il2Cpp => Il2CppDomain.Current,
        RuntimeBackend.Mono => MonoDomain.Current,
        _ => null
    };

    public static IRuntimeClass? GetObjectClass(nint obj)
    {
        if (obj == 0) return null;
        using var attachment = Attach();
        nint klass = Backend switch
        {
            RuntimeBackend.Il2Cpp => Il2CppFunctions.il2cpp_object_get_class(obj),
            RuntimeBackend.Mono => MonoFunctions.MonoObjectGetClass(obj),
            _ => 0
        };
        return klass == 0 ? null : IsIl2Cpp ? new Il2CppClass(klass) : new MonoClass(klass);
    }

    public static IDisposable Attach() => Attach(Backend);

    internal static IDisposable Attach(RuntimeBackend backend)
    {
        IAppDomain? domain = backend switch { RuntimeBackend.Mono => MonoDomain.Current, RuntimeBackend.Il2Cpp => Il2CppDomain.Current, _ => null };
        if (domain is null) throw new InvalidOperationException("The target runtime domain is not ready.");
        int thread = Environment.CurrentManagedThreadId;
        if (domain is MonoDomain mono) { mono.ThreadAttach(); return new Attachment(thread, mono.ThreadDetach); }
        var il2cpp = (Il2CppDomain)domain;
        il2cpp.ThreadAttach();
        return new Attachment(thread, il2cpp.ThreadDetach);
    }

    private sealed class Attachment(int thread, Action detach) : IDisposable
    {
        private Action? _detach = detach;
        public void Dispose()
        {
            if (_detach is null) return;
            if (thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Dispose a runtime attachment on the thread which acquired it; do not await inside the scope.");
            var action = _detach;
            action();
            _detach = null;
        }
    }
}

public enum RuntimeBackend { None, Il2Cpp, Mono }
