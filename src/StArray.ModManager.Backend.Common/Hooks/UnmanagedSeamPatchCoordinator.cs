using System.Runtime.InteropServices;

namespace StArray.ModManager.Backend.Common.Hooks;

/// <summary>cdecl bridge for an embedding native host's actual patch exclusion mechanism.</summary>
/// <remarks>Callback code and state must remain valid for the process lifetime. Enter must exclude
/// all native entry/trampoline callers, including driver threads; it returns only after they drain.</remarks>
public sealed class UnmanagedSeamPatchCoordinator : ISeamPatchCoordinator
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Enter(nint state, nint address, int length, int operation, out nint lease);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Leave(nint state, nint lease);
    private readonly Enter _enter;
    private readonly Leave _leave;
    private readonly nint _state;

    public UnmanagedSeamPatchCoordinator(nint enter, nint leave, nint state = 0)
    {
        if (enter == 0 || leave == 0) throw new ArgumentException("Both native patch callbacks are required.");
        _enter = Marshal.GetDelegateForFunctionPointer<Enter>(enter);
        _leave = Marshal.GetDelegateForFunctionPointer<Leave>(leave);
        _state = state;
    }

    public IDisposable EnterPatch(SeamPatchContext context)
    {
        int status = _enter(_state, context.Address, context.Length, (int)context.Operation, out nint lease);
        if (status != 0) throw new InvalidOperationException($"Native Seam patch coordinator rejected {context.Operation}: {status}.");
        return new Scope(this, lease);
    }

    private sealed class Scope(UnmanagedSeamPatchCoordinator owner, nint lease) : IDisposable
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _released;
        public void Dispose()
        {
            if (_released) return;
            if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Patch scopes are thread-affine.");
            int status = owner._leave(owner._state, lease);
            if (status != 0) throw new InvalidOperationException($"Native Seam patch coordinator exit failed: {status}. Retain and retry the scope.");
            _released = true;
        }
    }
}
