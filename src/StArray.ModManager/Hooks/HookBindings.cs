using System.Diagnostics;
using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;
using StArray.ModManager.Lifetimes;
using StArray.ModManager.Loading;
using StArray.ModManager.Runtime;

namespace StArray.ModManager.Hooks;

/// <summary>Runtime support for generated hook installers.</summary>
public sealed class HookBindings(IModContext context) : IDisposable, IQuiescentResource
{
    private static readonly object LibrariesGate = new();
    private static readonly Dictionary<string, nint> Libraries = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly ResourceScope _scope = new();
    public bool IsDisposed { get; private set; }

    public void Add<T>(nint target, T detour, CallingConvention convention, Action<T?> publishOriginal)
        where T : Delegate
    {
        if (target == 0) throw new InvalidOperationException("The hook resolver returned a null address.");
        var factory = GetService<INativeHookFactory>();
        var hook = factory is SeamNativeHookFactory seam
            ? seam.CreateReloadable(target, detour, convention) : factory.Create(target, detour);
        if (hook is not IQuiescentResource lifetime)
        {
            hook.Dispose();
            throw new InvalidOperationException("Generated hooks require a factory that drains callbacks.");
        }
        try { _scope.Own(new Binding<T>(hook, lifetime, publishOriginal)); }
        catch { hook.Dispose(); throw; }
        publishOriginal(hook.Original);
        hook.Enable();
    }

    public nint ResolveUnmanaged(string assembly, string @namespace, string type, string method,
        int parameterCount, string[]? parameterTypeNames)
    {
        var target = GetService<IUnmanagedHookResolver>().Resolve(assembly, @namespace, type, method,
            parameterCount, parameterTypeNames);
        return target != 0 ? target : throw new MissingMethodException($"[{assembly}] {@namespace}.{type}.{method}");
    }

    public nint ResolveNative(string library, string symbol) => NativeLibrary.GetExport(GetLibrary(library), symbol);

    public nint ResolveNative(string library, long rva)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Use a symbol or a custom address resolver for non-Windows targets.");
        ArgumentOutOfRangeException.ThrowIfNegative(rva);
        nint module = GetLibrary(library);
        using var process = Process.GetCurrentProcess();
        foreach (ProcessModule loaded in process.Modules)
            if (loaded.BaseAddress == module && rva < loaded.ModuleMemorySize)
                return module + (nint)rva;
        throw new ArgumentOutOfRangeException(nameof(rva), "The RVA is outside the loaded module.");
    }

    private nint GetLibrary(string library)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        if (OperatingSystem.IsWindows() && !Path.HasExtension(library)) library += ".dll";
        string local = Path.GetFullPath(library, context.ModDirectory);
        bool bareName = ModNativeLibraries.IsBareName(library);
        lock (LibrariesGate)
        {
            // Seam retains a pass-through trampoline after the Mod unloads.
            if (Libraries.TryGetValue(local, out var handle)) return handle;
            if (ModNativeLibraries.TryAcquireMapped(bareName ? library : local, out handle))
            {
                Libraries.Add(local, handle);
                return handle;
            }

            var path = File.Exists(local) ? local : ModNativeLibraries.Find(library, context.ModDirectory);
            if (path is not null && OperatingSystem.IsAndroid())
            {
                var relativePath = Path.GetRelativePath(context.ModDirectory, path);
                if (!relativePath.StartsWith("../", StringComparison.Ordinal))
                    path = ModNativeLibraries.Prepare(path,
                        (context as IModNativeLibraryContext)?.NativeLibraryCacheDirectory);
            }
            string key = path ?? local;
            if (Libraries.TryGetValue(key, out handle)) return handle;
            handle = NativeLibrary.Load(path ?? library);
            Libraries.Add(key, handle);
            return handle;
        }
    }

    private T GetService<T>() where T : class => context.Services.GetService(typeof(T)) as T
        ?? throw new InvalidOperationException($"The host has not supplied {typeof(T).Name}.");

    public void Quiesce() => _scope.Quiesce();

    public void Dispose()
    {
        _scope.Dispose();
        IsDisposed = true;
    }

    private sealed class Binding<T>(INativeHook<T> hook, IQuiescentResource lifetime, Action<T?> publish)
        : IDisposable, IQuiescentResource where T : Delegate
    {
        public void Quiesce() => lifetime.Quiesce();
        public void Dispose()
        {
            hook.Dispose();
            publish(null);
        }
    }
}
