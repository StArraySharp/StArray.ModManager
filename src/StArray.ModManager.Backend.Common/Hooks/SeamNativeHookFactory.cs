using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Backend.Common.Hooks;

/// <summary>Process-retained Seam entries with independently owned, drainable Mod callbacks.</summary>
/// <remarks>Supply a coordinator covering every native caller during first installation.
/// Disposing an owner retires its callback; the shared dispatcher and trampoline remain resident.</remarks>
public sealed partial class SeamNativeHookFactory : INativeHookFactory
{
    private static readonly object RegistryGate = new();
    private static readonly Dictionary<nint, object> Targets = [];
    private readonly ISeamPatchCoordinator _coordinator;

    public SeamNativeHookFactory(ISeamPatchCoordinator? patchCoordinator = null)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            throw new PlatformNotSupportedException("ModManager native dispatch requires JIT and Reflection.Emit.");
        _coordinator = patchCoordinator ?? SeamPatching.HostCoordinator;
    }

    public INativeHook<T> Create<T>(nint target, T detour) where T : Delegate =>
        CreateCore(target, detour, out _);

    private INativeHook<T> CreateCore<T>(nint target, T detour, out nint originalAddress) where T : Delegate
    {
        ArgumentNullException.ThrowIfNull(detour);
        if (target == 0) throw new ArgumentOutOfRangeException(nameof(target));
        Dispatcher<T> dispatcher;
        lock (RegistryGate)
        {
            if (!Targets.TryGetValue(target, out var stored))
            {
                dispatcher = new Dispatcher<T>(_coordinator);
                dispatcher.Prepare(target);
                // Register the canonical patch address as well, so a later owner using
                // the body rather than the original export can reuse the same entry.
                Targets.Add(target, dispatcher);
                if (dispatcher.Native.PatchAddress != target)
                    Targets.Add(dispatcher.Native.PatchAddress, dispatcher);
            }
            else dispatcher = stored as Dispatcher<T> ?? throw new InvalidOperationException(
                "This native entry already has a different delegate signature. Use the shared ABI delegate type.");
            lock (dispatcher.Operations)
            {
                if (!ReferenceEquals(dispatcher.Coordinator, _coordinator))
                    throw new InvalidOperationException("This native entry is bound to a different patch coordinator.");
                if (dispatcher.Owned) throw new InvalidOperationException("This native entry already has an active owner.");
                originalAddress = dispatcher.Native.OriginalAddress;
                dispatcher.Owned = true;
                return new Hook<T>(dispatcher, detour);
            }
        }
    }

    private sealed class Dispatcher<T>(ISeamPatchCoordinator coordinator) where T : Delegate
    {
        internal readonly object Operations = new();
        internal readonly ISeamPatchCoordinator Coordinator = coordinator;
        private readonly object _callbacks = new();
        private int _businessCalls;
        [ThreadStatic] private static Dictionary<Dispatcher<T>, int>? s_entered;
        internal SeamHook Native = null!;
        internal T Original = null!;
        private T _callback = null!, _selected = null!;
        internal bool Owned;

        internal void Prepare(nint target)
        {
            var invoke = typeof(T).GetMethod("Invoke")!;
            var signature = new[] { typeof(Dispatcher<T>) }.Concat(invoke.GetParameters().Select(p => p.ParameterType)).ToArray();
            var thunk = new DynamicMethod("SeamDispatch", invoke.ReturnType, signature, typeof(Dispatcher<T>), true);
            var il = thunk.GetILGenerator();
            var selected = il.DeclareLocal(typeof(T));
            var result = invoke.ReturnType == typeof(void) ? null : il.DeclareLocal(invoke.ReturnType);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(Dispatcher<T>).GetMethod(nameof(Acquire))!);
            il.Emit(OpCodes.Stloc, selected);
            il.BeginExceptionBlock();
            il.Emit(OpCodes.Ldloc, selected);
            for (int i = 1; i < signature.Length; i++) il.Emit(OpCodes.Ldarg, i);
            il.Emit(OpCodes.Callvirt, invoke);
            if (result is not null) il.Emit(OpCodes.Stloc, result);
            il.BeginFinallyBlock();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, selected);
            il.Emit(OpCodes.Call, typeof(Dispatcher<T>).GetMethod(nameof(Release))!);
            il.EndExceptionBlock();
            if (result is not null) il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);
            _callback = (T)thunk.CreateDelegate(typeof(T), this);
            Native = global::Seam.PrepareUnManaged(target, _callback, out _, new SeamOptions { PatchCoordinator = Coordinator });
            Original = Native.GetOriginal<T>();
            _selected = Original; // Prepare has not modified the entry: publication is complete before Enable.
        }

        public T Acquire()
        {
            lock (_callbacks)
            {
                var selected = _selected;
                if (!ReferenceEquals(selected, Original))
                {
                    var entered = s_entered ??= [];
                    entered[this] = entered.GetValueOrDefault(this) + 1;
                    _businessCalls++;
                }
                return selected;
            }
        }

        public void Release(T selected)
        {
            if (ReferenceEquals(selected, Original)) return;
            lock (_callbacks)
            {
                var entered = s_entered!;
                if (entered[this] == 1) entered.Remove(this); else entered[this]--;
                if (--_businessCalls == 0) Monitor.PulseAll(_callbacks);
            }
        }

        internal void Select(T selected) { lock (_callbacks) _selected = selected; }
        internal void AssertNotEntered()
        {
            if (s_entered?.ContainsKey(this) == true)
                throw new InvalidOperationException("Quiesce or dispose a native hook outside its own callback.");
        }
        internal void Drain() { lock (_callbacks) while (_businessCalls != 0) Monitor.Wait(_callbacks); }
    }

    private sealed class Hook<T>(Dispatcher<T> dispatcher, T detour) : INativeHook<T>, IQuiescentResource where T : Delegate
    {
        private T? _detour = detour;
        private bool _enabled, _quiesced;
        public T Original => dispatcher.Original;

        public void Enable()
        {
            lock (dispatcher.Operations)
            {
                ObjectDisposedException.ThrowIf(_detour is null, this);
                if (_quiesced) throw new InvalidOperationException("A quiesced hook owner cannot be enabled again.");
                if (_enabled) return;
                // Keep callbacks forwarding to Original until Seam has completed its first
                // coordinated entry write. A failed installation never publishes user state.
                dispatcher.Native.Enable();
                dispatcher.Select(_detour);
                _enabled = true;
            }
        }

        public void Disable()
        {
            lock (dispatcher.Operations)
            {
                if (_detour is null) return;
                dispatcher.Select(dispatcher.Original);
                dispatcher.Native.Disable();
                _enabled = false;
            }
        }

        public void Quiesce()
        {
            dispatcher.AssertNotEntered();
            lock (dispatcher.Operations)
            {
                if (_detour is null) return;
                _quiesced = true;
                Disable();
            }
            // The Mod drain is separate from Seam.Quiesce (which excludes *all* native
            // executions). It must not wait while holding a hook operation/registry lock.
            dispatcher.Drain();
        }

        public void Dispose()
        {
            Quiesce();
            lock (dispatcher.Operations)
            {
                if (_detour is null) return;
                dispatcher.Select(dispatcher.Original);
                _detour = null;
                dispatcher.Owned = false;
                // Never Release Seam's executable mappings during Mod/Host shutdown.
                // Native threads and cached Vulkan entry pointers can still reach them.
            }
        }
    }
}
