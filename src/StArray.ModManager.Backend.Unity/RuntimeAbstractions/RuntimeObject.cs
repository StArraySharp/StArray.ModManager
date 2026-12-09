using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>A borrowed target-runtime object. Use RuntimeGcHandle when retaining it across calls/GC.</summary>
public readonly unsafe struct RuntimeObject(nint ptr)
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public nint Invoke(string methodName, int paramCount, nint[]? args = null)
    {
        if (Ptr == 0) throw new InvalidOperationException("Cannot invoke a null target object.");
        using var attachment = RuntimeManager.Attach();
        var klass = RuntimeManager.GetObjectClass(Ptr);
        var method = klass?.GetMethod(methodName, paramCount)
            ?? throw new MissingMethodException(methodName);
        return method.Invoke(InvocationTarget(klass!), args);
    }
    /// <summary>Invokes a resolved instance method, including the required unboxing of boxed value-type targets.</summary>
    public nint Invoke(IRuntimeMethod method, nint[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (Ptr == 0) throw new InvalidOperationException("Cannot invoke a null target object.");
        if (method.IsStatic) throw new ArgumentException("An instance invocation requires an instance method.", nameof(method));
        using var attachment = RuntimeManager.Attach();
        var klass = RuntimeManager.GetObjectClass(Ptr)
            ?? throw new InvalidOperationException("The target object has no runtime class.");
        return method.Invoke(InvocationTarget(klass), args);
    }
    public nint Invoke(string methodName, nint[]? args = null) => Invoke(methodName, args?.Length ?? 0, args);
    public void InvokeVoid(string methodName, int paramCount = 0, nint[]? args = null) => Invoke(methodName, paramCount, args);
    public T InvokeUnbox<T>(string methodName, int paramCount = 0, nint[]? args = null) where T : unmanaged
    {
        using var attachment = RuntimeManager.Attach();
        if (Ptr == 0) throw new InvalidOperationException("Cannot invoke a null target object.");
        var klass = RuntimeManager.GetObjectClass(Ptr);
        var method = klass?.GetMethod(methodName, paramCount)
            ?? throw new MissingMethodException(methodName);
        return method.InvokeUnbox<T>(InvocationTarget(klass!), args);
    }
    /// <summary>Invokes a resolved instance method and unboxes a blittable return value.</summary>
    public T InvokeUnbox<T>(IRuntimeMethod method, nint[]? args = null) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(method);
        if (Ptr == 0) throw new InvalidOperationException("Cannot invoke a null target object.");
        if (method.IsStatic) throw new ArgumentException("An instance invocation requires an instance method.", nameof(method));
        using var attachment = RuntimeManager.Attach();
        var klass = RuntimeManager.GetObjectClass(Ptr)
            ?? throw new InvalidOperationException("The target object has no runtime class.");
        return method.InvokeUnbox<T>(InvocationTarget(klass), args);
    }
    public RuntimeObject? InvokeObject(string methodName, int paramCount = 0, nint[]? args = null)
    {
        nint result = Invoke(methodName, paramCount, args);
        return result == 0 ? null : new RuntimeObject(result);
    }
    public T GetField<T>(string name) where T : unmanaged
    {
        using var attachment = RuntimeManager.Attach();
        return ResolveField(name).GetValue<T>(Ptr);
    }
    public void SetField<T>(string name, T value) where T : unmanaged
    {
        using var attachment = RuntimeManager.Attach();
        ResolveField(name).SetValue(Ptr, value);
    }
    private IRuntimeField ResolveField(string name) => RuntimeManager.GetObjectClass(Ptr)?.GetField(name)
        ?? throw new MissingFieldException(name);
    private nint InvocationTarget(IRuntimeClass klass) => RuntimeManager.IsIl2Cpp
        ? (Il2CppFunctions.il2cpp_class_is_valuetype(klass.Ptr) ? Il2CppFunctions.il2cpp_object_unbox(Ptr) : Ptr)
        : (MonoFunctions.MonoClassIsValuetype(klass.Ptr) ? MonoFunctions.MonoObjectUnbox(Ptr) : Ptr);
    public static T Unbox<T>(nint boxed) where T : unmanaged
    {
        if (boxed == 0) return default;
        using var attachment = RuntimeManager.Attach();
        var klass = RuntimeManager.GetObjectClass(boxed)
            ?? throw new InvalidOperationException("The boxed target value has no runtime class.");
        nint data = RuntimeManager.IsIl2Cpp
            ? Il2CppFunctions.il2cpp_object_unbox(boxed)
            : MonoFunctions.MonoObjectUnbox(boxed);
        if (data == 0) throw new InvalidOperationException("The target runtime could not unbox the returned value.");
        if (klass.ValueSize != sizeof(T))
            throw new ArgumentException($"The target value is {klass.ValueSize} byte(s), but {typeof(T).Name} is {sizeof(T)} byte(s).");
        return *(T*)data;
    }
    public T GetField<T>(IRuntimeField field) where T : unmanaged => field.GetValue<T>(Ptr);
    public void SetField<T>(IRuntimeField field, T value) where T : unmanaged => field.SetValue(Ptr, value);
    public nint this[string name] { get => GetField<nint>(name); set => SetField(name, value); }
    public static RuntimeObject? New(string assembly, string ns, string className) =>
        RuntimeManager.GetDomain() is { } domain ? New(domain, assembly, ns, className) : null;
    /// <summary>Allocates an uninitialized target object; invoke its constructor separately.</summary>
    public static RuntimeObject? New(IAppDomain domain, string assembly, string ns, string className)
    {
        using var attachment = RuntimeManager.Attach();
        nint obj = domain.OpenAssembly(assembly)?.GetClass(ns, className)?.New() ?? 0;
        return obj == 0 ? null : new RuntimeObject(obj);
    }
    public override string ToString()
    {
        if (Ptr == 0) return "null";
        using var attachment = RuntimeManager.Attach();
        var result = InvokeObject("ToString");
        if (result is not { } value) return $"RuntimeObject(0x{Ptr:X})";
        using var root = new RuntimeGcHandle(value.Ptr, pinned: true);
        return new RuntimeString(root.Target).ToString();
    }
    public static implicit operator nint(RuntimeObject obj) => obj.Ptr;
    public static implicit operator RuntimeObject(nint obj) => new(obj);
}

public readonly struct RuntimeObject<T>(nint ptr) where T : UnmanagedObject
{
    public nint Ptr { get; } = ptr;
    public RuntimeObject(RuntimeObject obj) : this(obj.Ptr) { }
    public bool IsValid => Ptr != 0;
    public T GetInstance() => Ptr == 0 ? throw new InvalidOperationException("Cannot wrap a null target object.")
        : (T)(Activator.CreateInstance(typeof(T), Ptr) ?? throw new MissingMethodException(typeof(T).FullName, ".ctor(nint)"));
    public RuntimeObject AsRuntimeObject() => new(Ptr);
    public nint Invoke(string name, int paramCount, nint[]? args = null) => AsRuntimeObject().Invoke(name, paramCount, args);
    public nint Invoke(string name, nint[]? args = null) => AsRuntimeObject().Invoke(name, args);
    public void InvokeVoid(string name, int paramCount = 0, nint[]? args = null) => AsRuntimeObject().InvokeVoid(name, paramCount, args);
    public TResult InvokeUnbox<TResult>(string name, int paramCount = 0, nint[]? args = null) where TResult : unmanaged => AsRuntimeObject().InvokeUnbox<TResult>(name, paramCount, args);
    public RuntimeObject? InvokeObject(string name, int paramCount = 0, nint[]? args = null) => AsRuntimeObject().InvokeObject(name, paramCount, args);
    public TValue GetField<TValue>(string name) where TValue : unmanaged => AsRuntimeObject().GetField<TValue>(name);
    public void SetField<TValue>(string name, TValue value) where TValue : unmanaged => AsRuntimeObject().SetField(name, value);
    public TValue GetField<TValue>(IRuntimeField field) where TValue : unmanaged => field.GetValue<TValue>(Ptr);
    public void SetField<TValue>(IRuntimeField field, TValue value) where TValue : unmanaged => field.SetValue(Ptr, value);
    public nint this[string name] { get => GetField<nint>(name); set => SetField(name, value); }
    public static implicit operator RuntimeObject(RuntimeObject<T> obj) => new(obj.Ptr);
    public static implicit operator RuntimeObject<T>(RuntimeObject obj) => new(obj);
    public static implicit operator RuntimeObject<T>(nint obj) => new(obj);
    public static implicit operator nint(RuntimeObject<T> obj) => obj.Ptr;
}
