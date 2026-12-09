using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Backend.Common.Hooks;

public sealed partial class SeamNativeHookFactory
{
    /// <summary>Creates a hook without retaining the Mod's delegate type in the resident dispatcher.</summary>
    public INativeHook<T> CreateReloadable<T>(nint target, T detour, CallingConvention convention) where T : Delegate
    {
        ArgumentNullException.ThrowIfNull(detour);
        var abi = ReloadableDelegates.Get(typeof(T), convention);
        var create = typeof(SeamNativeHookFactory).GetMethod(nameof(CreateReloadableCore),
            BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(typeof(T), abi);
        return (INativeHook<T>)create.Invoke(this, BindingFlags.DoNotWrapExceptions, null, [target, detour], null)!;
    }

    private INativeHook<T> CreateReloadableCore<T, TAbi>(nint target, T detour)
        where T : Delegate where TAbi : Delegate
    {
        var adapter = (TAbi)Delegate.Combine(detour.GetInvocationList().Select(callback =>
            callback.Method.CreateDelegate(typeof(TAbi), callback.Target)).ToArray())!;
        var owner = CreateCore(target, adapter, out var originalAddress);
        try { return new ReloadableOwner<T, TAbi>(owner, Marshal.GetDelegateForFunctionPointer<T>(originalAddress)); }
        catch { owner.Dispose(); throw; }
    }

    private sealed class ReloadableOwner<T, TAbi>(INativeHook<TAbi> owner, T original)
        : INativeHook<T>, IQuiescentResource where T : Delegate where TAbi : Delegate
    {
        public T Original => original;
        public void Enable() => owner.Enable();
        public void Disable() => owner.Disable();
        public void Quiesce() => ((IQuiescentResource)owner).Quiesce();
        public void Dispose() => owner.Dispose();
    }

    private static class ReloadableDelegates
    {
        private static readonly ModuleBuilder Module = AssemblyBuilder
            .DefineDynamicAssembly(new AssemblyName("ModManager.HookDelegates"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Delegates");
        private static readonly List<(CallingConvention Convention, Type[] Signature, Type Delegate)> Types = [];

        internal static Type Get(Type delegateType, CallingConvention convention)
        {
            var invoke = delegateType.GetMethod("Invoke")!;
            var parameters = invoke.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            Type[] signature = [invoke.ReturnType, .. parameters];
            if (signature.Any(type => type.IsCollectible || !type.IsVisible || type.IsByRef))
                throw new NotSupportedException("Reloadable hooks require public, non-collectible ABI types passed by value or pointer.");

            lock (Types)
            {
                foreach (var registered in Types)
                    if (registered.Convention == convention && registered.Signature.SequenceEqual(signature))
                        return registered.Delegate;

                var type = Module.DefineType($"HookDelegate{Types.Count}", TypeAttributes.Public | TypeAttributes.Sealed,
                    typeof(MulticastDelegate));
                type.SetCustomAttribute(new CustomAttributeBuilder(typeof(UnmanagedFunctionPointerAttribute)
                    .GetConstructor([typeof(CallingConvention)])!, [convention]));
                type.DefineConstructor(MethodAttributes.Public | MethodAttributes.RTSpecialName,
                    CallingConventions.Standard, [typeof(object), typeof(nint)])
                    .SetImplementationFlags(MethodImplAttributes.Runtime);
                type.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot,
                    invoke.ReturnType, parameters).SetImplementationFlags(MethodImplAttributes.Runtime);
                var result = type.CreateType()!;
                Types.Add((convention, signature, result));
                return result;
            }
        }
    }
}
