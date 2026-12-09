using System.Runtime.InteropServices;
using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>A fluent, runtime-neutral reflection entry point for an attached Unity Mono or IL2CPP runtime.</summary>
public sealed class UnityApi(IAppDomain domain)
{
    public IAppDomain Domain { get; } = domain ?? throw new ArgumentNullException(nameof(domain));

    /// <summary>Resolves an assembly through the target runtime by simple name or filename.</summary>
    public UnityAssemblyQuery Assembly(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Domain.IsValid) throw new InvalidOperationException("The target Unity domain is not valid.");
        var assembly = Domain.OpenAssembly(name)
            ?? throw new FileNotFoundException($"Target runtime assembly '{name}' was not found.", name);
        return new UnityAssemblyQuery(assembly);
    }

    public IReadOnlyList<IRuntimeAssembly> Assemblies() => Domain.GetAssemblies();

    /// <summary>Gets the concrete target type of an existing object, including an already-constructed generic type.</summary>
    public UnityClassQuery TypeOf(RuntimeObject instance)
    {
        if (!instance.IsValid) throw new ArgumentException("A non-null target object is required.", nameof(instance));
        using var attachment = RuntimeManager.Attach();
        var type = RuntimeManager.GetObjectClass(instance.Ptr)
            ?? throw new TypeLoadException($"The target object at 0x{instance.Ptr:X} has no runtime type.");
        return new UnityClassQuery(type);
    }

    public UnityClassQuery TypeOf(UnmanagedObject instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return TypeOf(new RuntimeObject(instance.Ptr));
    }

    /// <summary>Resolves a target System.Type object to its runtime class metadata.</summary>
    public UnityClassQuery TypeFromObject(RuntimeObject targetType)
    {
        if (!targetType.IsValid) throw new ArgumentException("A non-null target System.Type object is required.", nameof(targetType));
        using var attachment = RuntimeManager.Attach();
        nint klass = RuntimeManager.IsIl2Cpp
            ? Il2CppFunctions.il2cpp_class_from_system_type(targetType.Ptr)
            : MonoFunctions.MonoTypeGetClass(MonoFunctions.MonoReflectionTypeGetType(targetType.Ptr));
        if (klass == 0) throw new TypeLoadException("The target System.Type object could not be resolved to runtime metadata.");
        return new UnityClassQuery(RuntimeManager.IsIl2Cpp ? new Il2CppClass(klass) : new MonoClass(klass));
    }

    /// <summary>Creates a borrowed target-runtime string. Root it before retaining it across target GC.</summary>
    public RuntimeObject NewString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var attachment = RuntimeManager.Attach();
        nint pointer = Domain.NewString(value);
        if (pointer == 0) throw new InvalidOperationException("The target runtime failed to create a string.");
        return new RuntimeObject(pointer);
    }

    /// <summary>Creates a target-runtime string and immediately places it behind a strong target GC root.</summary>
    public RuntimeGcHandle NewStringRooted(string value, bool pinned = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var attachment = RuntimeManager.Attach();
        nint pointer = Domain.NewString(value);
        if (pointer == 0) throw new InvalidOperationException("The target runtime failed to create a string.");
        return new RuntimeGcHandle(pointer, pinned);
    }

    /// <summary>Creates a target-runtime GC root for an object that must survive later target GC.</summary>
    public RuntimeGcHandle Root(RuntimeObject value, bool pinned = false) => new(value.Ptr, pinned);

    public RuntimeGcHandle Root(UnmanagedObject value, bool pinned = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new RuntimeGcHandle(value.Ptr, pinned);
    }
}

public sealed class UnityAssemblyQuery(IRuntimeAssembly assembly)
{
    public IRuntimeAssembly Metadata { get; } = assembly ?? throw new ArgumentNullException(nameof(assembly));

    public UnityClassQuery Class(string namespaze, string name)
    {
        ArgumentNullException.ThrowIfNull(namespaze);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var type = Metadata.GetClass(namespaze, name)
            ?? throw new TypeLoadException($"Target type '{namespaze}.{name}' was not found in '{Metadata.Name}'.");
        return new UnityClassQuery(type);
    }
}

public sealed class UnityClassQuery(IRuntimeClass type)
{
    public IRuntimeClass Metadata { get; } = type ?? throw new ArgumentNullException(nameof(type));

    /// <summary>Closes a target generic type definition using target-runtime type metadata.</summary>
    public UnityClassQuery MakeGenericType(params UnityClassQuery[] typeArguments)
    {
        ArgumentNullException.ThrowIfNull(typeArguments);
        var arguments = new IRuntimeClass[typeArguments.Length];
        for (int i = 0; i < arguments.Length; i++)
            arguments[i] = typeArguments[i]?.Metadata ?? throw new ArgumentException($"Generic type argument {i} is null.", nameof(typeArguments));
        return new UnityClassQuery(UnityGenericReflection.MakeGenericType(Metadata, arguments));
    }

    public UnityMethodSelector Method(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new UnityMethodSelector(Metadata, name);
    }

    public UnityFieldSelector Field(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var field = Metadata.GetField(name) ?? throw new MissingFieldException(Metadata.Name, name);
        return new UnityFieldSelector(field);
    }

    /// <summary>Allocates an uninitialized target object. Call its constructor separately when required.</summary>
    public RuntimeObject NewUninitialized()
    {
        nint pointer = Metadata.New();
        if (pointer == 0) throw new InvalidOperationException($"The target runtime could not allocate '{Metadata.Name}'.");
        return new RuntimeObject(pointer);
    }
}

public sealed class UnityMethodSelector(IRuntimeClass declaringType, string name)
{
    public UnityMethodCall WithParameterCount(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var method = declaringType.GetMethod(name, count)
            ?? throw new MissingMethodException($"{declaringType.Namespace}.{declaringType.Name}.{name} with {count} parameter(s)");
        return new UnityMethodCall(method);
    }

    public UnityMethodCall WithParameterTypes(params string[] parameterTypeNames)
    {
        ArgumentNullException.ThrowIfNull(parameterTypeNames);
        var method = declaringType.GetMethod(name, parameterTypeNames)
            ?? throw new MissingMethodException($"{declaringType.Namespace}.{declaringType.Name}.{name}({string.Join(", ", parameterTypeNames)})");
        return new UnityMethodCall(method);
    }
}

public sealed unsafe class UnityMethodCall
{
    private readonly RuntimeArgument[] _arguments;

    public IRuntimeMethod Metadata { get; }

    internal UnityMethodCall(IRuntimeMethod method, nint target = 0, bool hasTarget = false,
        bool staticSelected = false, RuntimeArgument[]? arguments = null)
    {
        Metadata = method ?? throw new ArgumentNullException(nameof(method));
        Target = target;
        HasTarget = hasTarget;
        StaticSelected = staticSelected;
        _arguments = arguments ?? [];
    }

    private nint Target { get; }
    private bool HasTarget { get; }
    private bool StaticSelected { get; }

    public UnityMethodCall On(RuntimeObject instance)
    {
        if (Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is static; use Static().");
        if (!instance.IsValid) throw new ArgumentException("An instance method requires a non-null target object.", nameof(instance));
        return new UnityMethodCall(Metadata, instance.Ptr, hasTarget: true, arguments: _arguments);
    }

    public UnityMethodCall On(UnmanagedObject instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is static; use Static().");
        if (instance.Ptr == 0) throw new ArgumentException("An instance method requires a non-null target object.", nameof(instance));
        return new UnityMethodCall(Metadata, instance.Ptr, hasTarget: true, arguments: _arguments);
    }

    public UnityMethodCall Static()
    {
        if (!Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is an instance method; use On(instance).");
        return new UnityMethodCall(Metadata, staticSelected: true, arguments: _arguments);
    }

    public UnityMethodCall WithArguments(params RuntimeArgument[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return new UnityMethodCall(Metadata, Target, HasTarget, StaticSelected, (RuntimeArgument[])arguments.Clone());
    }

    /// <summary>Closes a generic method definition using target-runtime type metadata.</summary>
    public UnityMethodCall MakeGenericMethod(params UnityClassQuery[] typeArguments)
    {
        ArgumentNullException.ThrowIfNull(typeArguments);
        var arguments = new IRuntimeClass[typeArguments.Length];
        for (int i = 0; i < arguments.Length; i++)
            arguments[i] = typeArguments[i]?.Metadata ?? throw new ArgumentException($"Generic method argument {i} is null.", nameof(typeArguments));
        var method = UnityGenericReflection.MakeGenericMethod(Metadata, arguments);
        return new UnityMethodCall(method, Target, HasTarget, StaticSelected, _arguments);
    }

    /// <summary>Invokes and returns the raw target-runtime object pointer (borrowed).</summary>
    public nint Invoke()
    {
        ValidateInvocation();
        if (Metadata is RuntimeReflectionMethod reflectionMethod)
            return reflectionMethod.InvokeArguments(HasTarget ? Target : 0, _arguments);
        return InvokeWithArguments((target, args) => Metadata.IsStatic
            ? Metadata.InvokeStatic(args)
            : new RuntimeObject(target).Invoke(Metadata, args));
    }

    /// <summary>Invokes and unboxes a blittable value return.</summary>
    public T InvokeUnbox<T>() where T : unmanaged
    {
        ValidateInvocation();
        if (Metadata is RuntimeReflectionMethod reflectionMethod)
        {
            nint result = reflectionMethod.InvokeArguments(HasTarget ? Target : 0, _arguments);
            return result == 0 ? default : RuntimeObject.Unbox<T>(result);
        }
        return InvokeWithArguments((target, args) => Metadata.IsStatic
            ? Metadata.InvokeStaticUnbox<T>(args)
            : new RuntimeObject(target).InvokeUnbox<T>(Metadata, args));
    }

    /// <summary>Invokes and wraps a reference return as a borrowed object.</summary>
    public RuntimeObject? InvokeObject()
    {
        nint pointer = Invoke();
        return pointer == 0 ? null : new RuntimeObject(pointer);
    }

    public void InvokeVoid() => _ = Invoke();

    private TResult InvokeWithArguments<TResult>(Func<nint, nint[]?, TResult> invoke)
    {
        var pointers = _arguments.Length == 0 ? null : new nint[_arguments.Length];
        var allocations = _arguments.Length == 0 ? null : new nint[_arguments.Length];
        try
        {
            for (int i = 0; i < _arguments.Length; i++)
            {
                ref readonly var argument = ref _arguments[i];
                if (argument.IsObject)
                {
                    pointers![i] = argument.ObjectPointer;
                    continue;
                }

                var bytes = argument.ValueBytes;
                nint storage = (nint)NativeMemory.Alloc((nuint)bytes.Length);
                if (storage == 0) throw new OutOfMemoryException();
                allocations![i] = storage;
                bytes.AsSpan().CopyTo(new Span<byte>((void*)storage, bytes.Length));
                pointers![i] = storage;
            }
            return invoke(HasTarget ? Target : 0, pointers);
        }
        finally
        {
            if (allocations is not null)
                foreach (nint allocation in allocations)
                    if (allocation != 0) NativeMemory.Free((void*)allocation);
        }
    }

    private void ValidateInvocation()
    {
        if (!Metadata.IsStatic && !HasTarget)
            throw new InvalidOperationException($"Instance method '{Metadata.Name}' needs On(instance).");
        if (Metadata.IsStatic && !StaticSelected)
            throw new InvalidOperationException($"Static method '{Metadata.Name}' needs Static().");
        if (Metadata.IsStatic && HasTarget)
            throw new InvalidOperationException($"Static method '{Metadata.Name}' cannot be called on an instance.");
        if (Metadata.ParamCount != (uint)_arguments.Length)
            throw new ArgumentException($"'{Metadata.Name}' expects {Metadata.ParamCount} argument(s), but {_arguments.Length} were supplied.");
    }
}

public sealed class UnityFieldSelector(IRuntimeField field)
{
    public IRuntimeField Metadata { get; } = field ?? throw new ArgumentNullException(nameof(field));

    public UnityFieldAccess On(RuntimeObject instance)
    {
        if (Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is static; use Static().");
        if (!instance.IsValid) throw new ArgumentException("An instance field requires a non-null target object.", nameof(instance));
        return new UnityFieldAccess(Metadata, instance.Ptr, hasTarget: true);
    }

    public UnityFieldAccess On(UnmanagedObject instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is static; use Static().");
        if (instance.Ptr == 0) throw new ArgumentException("An instance field requires a non-null target object.", nameof(instance));
        return new UnityFieldAccess(Metadata, instance.Ptr, hasTarget: true);
    }

    public UnityFieldAccess Static()
    {
        if (!Metadata.IsStatic) throw new InvalidOperationException($"'{Metadata.Name}' is an instance field; use On(instance).");
        return new UnityFieldAccess(Metadata, 0, hasTarget: true);
    }
}

public sealed class UnityFieldAccess(IRuntimeField field, nint target, bool hasTarget)
{
    public IRuntimeField Metadata { get; } = field;
    private nint Target { get; } = target;
    private bool HasTarget { get; } = hasTarget;

    public T Get<T>() where T : unmanaged => Metadata.GetValue<T>(GetTarget());
    public void Set<T>(T value) where T : unmanaged => Metadata.SetValue(GetTarget(), value);

    public RuntimeObject? GetObject()
    {
        nint pointer = Get<nint>();
        return pointer == 0 ? null : new RuntimeObject(pointer);
    }

    /// <summary>Stores a borrowed target object pointer. Keep it rooted for as long as the target may collect.</summary>
    public void SetObject(RuntimeObject? value) => Set(value?.Ptr ?? 0);
    public void SetUnmanagedObject(UnmanagedObject? value) => Set(value?.Ptr ?? 0);

    private nint GetTarget() => HasTarget ? Target
        : throw new InvalidOperationException($"Field '{Metadata.Name}' needs On(instance) or Static().");
}

/// <summary>A method argument whose ABI is explicit: value storage or a target-runtime object pointer.</summary>
public readonly struct RuntimeArgument
{
    private readonly byte[]? _valueBytes;
    internal bool IsObject { get; }
    internal nint ObjectPointer { get; }
    internal byte[] ValueBytes => _valueBytes ?? throw new InvalidOperationException("This is an object argument.");

    private RuntimeArgument(byte[] bytes)
    {
        _valueBytes = bytes;
        ObjectPointer = 0;
        IsObject = false;
    }

    private RuntimeArgument(nint pointer)
    {
        _valueBytes = null;
        ObjectPointer = pointer;
        IsObject = true;
    }

    /// <summary>Copies an unmanaged value into temporary native storage for one invocation.</summary>
    public static RuntimeArgument FromValue<T>(T value) where T : unmanaged
    {
        ReadOnlySpan<T> valueSpan = MemoryMarshal.CreateReadOnlySpan(ref value, 1);
        return new RuntimeArgument(MemoryMarshal.AsBytes(valueSpan).ToArray());
    }

    internal static RuntimeArgument FromBytes(ReadOnlySpan<byte> bytes) => new(bytes.ToArray());

    /// <summary>Passes a borrowed target-runtime object reference, or null.</summary>
    public static RuntimeArgument FromObject(RuntimeObject? value) => new(value?.Ptr ?? 0);

    public static RuntimeArgument FromUnmanagedObject(UnmanagedObject? value) => new(value?.Ptr ?? 0);
}
