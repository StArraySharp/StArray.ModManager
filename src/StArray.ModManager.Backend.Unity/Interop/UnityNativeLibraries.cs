using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Native;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Backend.Unity.Interop;

internal static class UnityNativeLibraries
{
    private static readonly object Gate = new();
    private static readonly Dictionary<RuntimeBackend, nint> Handles = [];
    private static readonly Dictionary<RuntimeBackend, IDisposable> Registrations = [];

    internal static void Configure(RuntimeBackend backend, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string symbol = backend switch
        {
            RuntimeBackend.Mono => "mono_get_root_domain",
            RuntimeBackend.Il2Cpp => "il2cpp_domain_get",
            _ => throw new ArgumentOutOfRangeException(nameof(backend))
        };
        lock (Gate)
        {
            if (!LoadedNativeLibrary.TryAcquire(path, out var handle))
                throw new DllNotFoundException($"The target runtime is not loaded: {path}. This adapter does not start a second runtime.");
            bool retain = false;
            try
            {
                if (!NativeLibrary.TryGetExport(handle, symbol, out _))
                    throw new EntryPointNotFoundException($"{path} does not export {symbol}.");
                if (Handles.TryGetValue(backend, out var previous))
                {
                    if (previous != handle) throw new InvalidOperationException("A runtime's cached P/Invoke bindings cannot be redirected to a different module.");
                    return;
                }
                string placeholder = backend == RuntimeBackend.Mono ? "MONO_LIBRARY_NAME" : "IL2CPP_LIBRARY_NAME";
                // Independent registrations intentionally share this importing assembly.
                var registration = NativeLibraryResolver.Register(typeof(UnityNativeLibraries).Assembly,
                    (in NativeLibraryRequest request) => request.LibraryName == placeholder ? handle : 0, priority: 100);
                Handles.Add(backend, handle);
                Registrations.Add(backend, registration);
                retain = true; // Target runtimes and their cached import bindings live until process exit.
            }
            finally { if (!retain) LoadedNativeLibrary.Release(handle); }
        }
    }
}
