using StArray.ModManager.Backend.Unity.Interop;
using StArray.ModManager.Il2Cpp;
using StArray.ModManager.RuntimeAbstractions;
using StArray.ModManager.Backend.Unity.Scheduling;
using StArray.ModManager.Backend.Common.Hooks;

namespace StArray.ModManager.Backend.Unity;

public sealed record UnityBackendOptions
{
    public RuntimeBackend Backend { get; init; }
    public string? RuntimeLibraryPath { get; init; }
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(50);
    public Il2CppGcHandleAbi? Il2CppGcHandleAbi { get; init; }
}

/// <summary>Optional target-runtime service. No dependency on ModManagerHost or a graphics frontend.</summary>
public sealed class UnityBackendSession : IServiceProvider, IDisposable, IUnmanagedHookResolver
{
    private static readonly SemaphoreSlim Lease = new(1, 1);
    private readonly object _disposeGate = new();
    private int _disposed;
    public RuntimeBackend Backend { get; }
    public IAppDomain Domain { get; }
    public UnityApi Api { get; }
    public UnityMainThreadScheduler MainThread { get; } = new();
    private UnityBackendSession(RuntimeBackend backend, IAppDomain domain)
    {
        Backend = backend;
        Domain = domain;
        Api = new UnityApi(domain);
    }

    public static async Task<UnityBackendSession> AttachAsync(UnityBackendOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        if (!Enum.IsDefined(options.Backend)) throw new ArgumentOutOfRangeException(nameof(options));
        if (options.ReadyTimeout < TimeSpan.Zero || options.PollInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
        if (!await Lease.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("A Unity backend session is already active or attaching.");
        try
        {
            if (options.Il2CppGcHandleAbi is { } abi) Il2CppFunctions.ConfigureGcHandleAbi(abi);
            if (options.RuntimeLibraryPath is { } path)
            {
                if (options.Backend == RuntimeBackend.None) throw new ArgumentException("An explicit runtime library requires an explicit backend.");
                UnityNativeLibraries.Configure(options.Backend, path);
                RuntimeManager.SetBackend(options.Backend);
            }
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                var backend = options.RuntimeLibraryPath is not null ? options.Backend : RuntimeManager.Detect(options.Backend);
                if (backend != RuntimeBackend.None && (options.Backend == RuntimeBackend.None || options.Backend == backend))
                {
                    var domain = RuntimeManager.GetDomain();
                    if (domain is { IsValid: true } && HasUnityEngine(domain)) return new(backend, domain);
                }
                var remaining = options.ReadyTimeout - System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero) break;
                await Task.Delay(remaining < options.PollInterval ? remaining : options.PollInterval, cancellationToken).ConfigureAwait(false);
            } while (true);
            throw new TimeoutException("No ready Unity Mono/IL2CPP runtime with UnityEngine.Object was found. Supply the already-loaded target runtime explicitly when automatic module names do not match.");
        }
        catch { Lease.Release(); throw; }
    }

    private static bool HasUnityEngine(IAppDomain domain)
    {
        using var attachment = RuntimeManager.Attach();
        return domain.GetAssemblies().Any(a => a.Name is { } name &&
            (name == "UnityEngine.CoreModule" || name == "UnityEngine.CoreModule.dll" || name == "UnityEngine" || name == "UnityEngine.dll") &&
            a.GetClass("UnityEngine", "Object") is { IsValid: true });
    }

    public object? GetService(Type serviceType)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return serviceType == typeof(UnityBackendSession) ? this : serviceType == typeof(UnityApi) ? Api
            : serviceType == typeof(IAppDomain) ? Domain
            : serviceType == typeof(UnityMainThreadScheduler) ? MainThread
            : serviceType == typeof(IUnmanagedHookResolver) ? this : null;
    }

    nint IUnmanagedHookResolver.Resolve(string assembly, string @namespace, string type, string method,
        int parameterCount, string[]? parameterTypeNames)
    {
        lock (_disposeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            using var attachment = RuntimeManager.Attach();
            var targetClass = Domain.OpenAssembly(assembly)?.GetClass(@namespace, type);
            var target = parameterTypeNames is null ? targetClass?.GetMethod(method, parameterCount)
                : targetClass?.GetMethod(method, parameterTypeNames);
            return target is { IsValid: true } ? target.FunctionPtr : 0;
        }
    }
    public void Dispose()
    {
        // Check before entering the lifecycle lock: a worker can own it while draining this
        // very Update callback, so waiting here from that callback would deadlock both threads.
        if (MainThread.IsExecutingCurrentThread)
            throw new InvalidOperationException("Dispose the Unity session outside its Update callback.");
        lock (_disposeGate)
        {
            if (_disposed != 0) return;
            MainThread.Dispose();
            Volatile.Write(ref _disposed, 1);
            Lease.Release(); // The target engine/runtime and native imports remain process-owned.
        }
    }
}
