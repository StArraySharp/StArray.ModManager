using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>A strong GC root owned by the caller, independent of CLR GCHandle.</summary>
public sealed class RuntimeGcHandle : IDisposable
{
    private readonly object _gate = new();
    private readonly RuntimeBackend _backend;
    private nint _handle;
    public RuntimeGcHandle(nint target, bool pinned = false)
    {
        if (target == 0) throw new ArgumentNullException(nameof(target));
        _backend = RuntimeManager.Backend;
        using var attachment = RuntimeManager.Attach();
        _handle = _backend == RuntimeBackend.Il2Cpp ? Il2CppFunctions.il2cpp_gchandle_new(target, pinned)
            : (nint)MonoFunctions.MonoGCHandleNew(target, pinned);
        if (_handle == 0) throw new InvalidOperationException("The target runtime could not create a GC handle.");
    }
    public nint Target
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_handle == 0, this);
                using var attachment = RuntimeManager.Attach(_backend);
                return _backend == RuntimeBackend.Il2Cpp ? Il2CppFunctions.il2cpp_gchandle_get_target(_handle)
                    : MonoFunctions.MonoGCHandleGetTarget(checked((uint)_handle));
            }
        }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle == 0) return;
            using var attachment = RuntimeManager.Attach(_backend);
            if (_backend == RuntimeBackend.Il2Cpp) Il2CppFunctions.il2cpp_gchandle_free(_handle);
            else MonoFunctions.MonoGCHandleFree(checked((uint)_handle));
            _handle = 0;
        }
    }
}
