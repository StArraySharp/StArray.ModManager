using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Backend.Unity.Scheduling;

/// <summary>Optional pump hook for an explicitly selected non-generic instance void Update() method.</summary>
public sealed class UnityUpdateHook : IDisposable, IQuiescentResource
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void MonoUpdate(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Il2CppUpdate(nint self, nint methodInfo);
    private readonly IDisposable _hook;
    private readonly IQuiescentResource _quiescent;
    private readonly Action _enable;

    public UnityUpdateHook(INativeHookFactory hooks, IRuntimeMethod method, UnityMainThreadScheduler scheduler,
        Action<Exception>? diagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(hooks);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(scheduler);
        using var attachment = RuntimeManager.Attach();
        if (!method.IsValid || method.IsStatic || method.ParamCount != 0 || method.ReturnTypeName != "System.Void")
            throw new ArgumentException("Select a non-generic instance System.Void Update() method with no parameters.", nameof(method));
        nint target = method.FunctionPtr;
        if (target == 0) throw new ArgumentException("The target method has no native entry point.", nameof(method));
        void Pump()
        {
            try { scheduler.BindCurrentThread(); scheduler.Pump(); }
            catch (Exception error) { try { diagnostic?.Invoke(error); } catch { } }
        }
        IDisposable owner;
        if (RuntimeManager.IsMono)
        {
            INativeHook<MonoUpdate>? hook = null;
            hook = hooks.Create(target, new MonoUpdate(self => { hook!.Original(self); Pump(); }));
            owner = hook;
            _quiescent = hook as IQuiescentResource ?? throw MissingQuiescence(owner);
            _hook = owner;
            _enable = hook.Enable;
        }
        else
        {
            INativeHook<Il2CppUpdate>? hook = null;
            hook = hooks.Create(target, new Il2CppUpdate((self, info) => { hook!.Original(self, info); Pump(); }));
            owner = hook;
            _quiescent = hook as IQuiescentResource ?? throw MissingQuiescence(owner);
            _hook = owner;
            _enable = hook.Enable;
        }
    }
    private static Exception MissingQuiescence(IDisposable hook)
    { hook.Dispose(); return new ArgumentException("The native Hook factory must provide quiescent callback draining."); }
    /// <summary>Enable after registering this owner in the Mod resource scope. Failure remains cleanable.</summary>
    public void Enable() => _enable();
    public void Quiesce() => _quiescent.Quiesce();
    public void Dispose() { Quiesce(); _hook.Dispose(); }
}
