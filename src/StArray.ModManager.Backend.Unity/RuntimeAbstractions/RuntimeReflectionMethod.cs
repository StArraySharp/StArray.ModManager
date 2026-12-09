using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>
/// A closed generic method represented by the target's System.Reflection.MethodInfo. Some
/// Mono builds do not export reflection-to-MonoMethod conversion, so invocation stays in
/// target reflection and boxes value arguments using target metadata.
/// </summary>
internal sealed unsafe class RuntimeReflectionMethod : IRuntimeMethod, IDisposable
{
    private readonly RuntimeGcHandle _reflectionMethod;
    private int _disposed;

    internal RuntimeReflectionMethod(nint reflectionMethod)
        => _reflectionMethod = new RuntimeGcHandle(reflectionMethod, pinned: true);

    ~RuntimeReflectionMethod()
    {
        try { Dispose(); }
        catch { }
    }

    /// <summary>This wrapper's Ptr is the rooted target MethodInfo object, not a native code pointer.</summary>
    public nint Ptr => GetReflectionObject();
    public bool IsValid => Volatile.Read(ref _disposed) == 0;
    public string? Name => GetStringProperty("get_Name");
    public nint FunctionPtr => 0;
    public uint ParamCount
    {
        get
        {
            using var parameters = GetParameters();
            return checked((uint)new RuntimeArray(parameters.Target).Length);
        }
    }
    public bool IsStatic => ReadBooleanProperty("get_IsStatic");
    public bool IsGeneric => ReadBooleanProperty("get_IsGenericMethod");
    public string? ReturnTypeName
    {
        get
        {
            nint type = new RuntimeObject(GetReflectionObject()).Invoke("get_ReturnType", 0);
            if (type == 0) return null;
            using var root = new RuntimeGcHandle(type, pinned: true);
            var fullName = new RuntimeObject(root.Target).InvokeObject("get_FullName");
            if (fullName is not { } value) return null;
            using var fullNameRoot = new RuntimeGcHandle(value.Ptr, pinned: true);
            return new RuntimeString(fullNameRoot.Target).ToString();
        }
    }

    public nint GetReflectionObject()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _reflectionMethod.Target;
    }

    public nint Invoke(nint obj, nint[]? args = null)
    {
        var values = args ?? [];
        using var parameters = GetParameters();
        var metadata = new RuntimeArray(parameters.Target);
        if (values.Length != metadata.Length)
            throw new ArgumentException($"'{Name}' expects {metadata.Length} argument(s), but {values.Length} were supplied.", nameof(args));
        var runtimeArguments = new RuntimeArgument[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var type = GetParameterType(metadata[i], out bool isByRef);
            if (isByRef) throw new NotSupportedException("Reflection invocation of ref/out generic parameters is not supported yet.");
            runtimeArguments[i] = type.IsValueType
                ? values[i] == 0
                    ? throw new ArgumentException($"Value argument {i} has a null storage pointer.", nameof(args))
                    : RuntimeArgument.FromBytes(new ReadOnlySpan<byte>((void*)values[i], type.ValueSize))
                : RuntimeArgument.FromObject(values[i] == 0 ? null : new RuntimeObject(values[i]));
        }
        return InvokeArguments(obj, runtimeArguments);
    }

    public nint InvokeStatic(nint[]? args = null)
    {
        if (!IsStatic) throw new ArgumentException($"'{Name}' is an instance method.");
        return Invoke(0, args);
    }

    public T InvokeUnbox<T>(nint obj, nint[]? args = null) where T : unmanaged
    {
        nint result = Invoke(obj, args);
        return result == 0 ? default : RuntimeObject.Unbox<T>(result);
    }

    public T InvokeStaticUnbox<T>(nint[]? args = null) where T : unmanaged
    {
        if (!IsStatic) throw new ArgumentException($"'{Name}' is an instance method.");
        return InvokeUnbox<T>(0, args);
    }

    internal nint InvokeArguments(nint target, RuntimeArgument[] arguments)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (arguments.Length != ParamCount)
            throw new ArgumentException($"'{Name}' expects {ParamCount} argument(s), but {arguments.Length} were supplied.", nameof(arguments));
        if (IsStatic && target != 0) throw new ArgumentException("A static method cannot receive an instance target.", nameof(target));
        if (!IsStatic && target == 0) throw new ArgumentException("An instance method requires a non-null target.", nameof(target));

        using var attachment = RuntimeManager.Attach();
        using var targetRoot = target == 0 ? null : new RuntimeGcHandle(target, pinned: true);
        using var parametersRoot = GetParameters();
        var parameterInfos = new RuntimeArray(parametersRoot.Target);
        var domain = RuntimeManager.GetDomain() ?? throw new InvalidOperationException("The target runtime domain is not ready.");
        var objectClass = FindObjectClass(domain);
        nint objectArray = domain.NewArray(objectClass.Ptr, arguments.Length);
        if (objectArray == 0) throw new OutOfMemoryException("The target runtime could not allocate its reflection argument array.");
        using var argumentArrayRoot = new RuntimeGcHandle(objectArray, pinned: true);

        for (int i = 0; i < arguments.Length; i++)
        {
            using var parameterRoot = new RuntimeGcHandle(parameterInfos[i], pinned: true);
            var parameterType = GetParameterType(parameterRoot.Target, out bool isByRef);
            if (isByRef)
                throw new NotSupportedException("Reflection invocation of ref/out generic parameters is not supported yet.");

            ref readonly var argument = ref arguments[i];
            nint value = argument.IsObject ? argument.ObjectPointer : BoxValueArgument(parameterType, argument.ValueBytes);
            if (value != 0)
            {
                using var valueRoot = new RuntimeGcHandle(value, pinned: true);
                UnityGenericReflection.SetReferenceArrayElement(argumentArrayRoot.Target, i, valueRoot.Target);
            }
        }

        return new RuntimeObject(GetReflectionObject()).Invoke("Invoke", 2,
            [targetRoot?.Target ?? 0, argumentArrayRoot.Target]);
    }

    private nint BoxValueArgument(IRuntimeClass type, ReadOnlySpan<byte> value)
    {
        if (!type.IsValueType)
            throw new ArgumentException($"'{Name}' expects a reference argument at this position; provide RuntimeArgument.FromObject.");
        if (type.ValueSize != value.Length)
            throw new ArgumentException($"Target argument '{type.Name}' is {type.ValueSize} byte(s), but {value.Length} byte(s) were supplied.");
        fixed (byte* data = value)
            return RuntimeManager.IsIl2Cpp
                ? Il2CppFunctions.il2cpp_value_box(type.Ptr, (nint)data)
                : MonoFunctions.MonoValueBox(MonoDomain.Current!.Ptr, type.Ptr, (nint)data);
    }

    private static IRuntimeClass FindObjectClass(IAppDomain domain)
    {
        foreach (var assembly in domain.GetAssemblies())
            if (assembly.GetClass("System", "Object") is { IsValid: true } objectClass)
                return objectClass;
        throw new TypeLoadException("Could not find System.Object in the target runtime assemblies.");
    }

    private static IRuntimeClass GetParameterType(nint parameterInfo, out bool isByRef)
    {
        nint typeObject = new RuntimeObject(parameterInfo).Invoke("get_ParameterType", 0);
        if (typeObject == 0) throw new TypeLoadException("The target reflection parameter has no parameter type.");
        using var typeRoot = new RuntimeGcHandle(typeObject, pinned: true);
        isByRef = new RuntimeObject(typeRoot.Target).InvokeUnbox<byte>("get_IsByRef", 0) != 0;
        return UnityGenericReflection.ClassFromSystemType(typeRoot.Target);
    }

    private RuntimeGcHandle GetParameters()
    {
        nint parameters = new RuntimeObject(GetReflectionObject()).Invoke("GetParameters", 0);
        if (parameters == 0) throw new MissingMethodException($"Could not read the parameter metadata for '{Name}'.");
        return new RuntimeGcHandle(parameters, pinned: true);
    }

    private bool ReadBooleanProperty(string name)
        => new RuntimeObject(GetReflectionObject()).InvokeUnbox<byte>(name, 0) != 0;

    private string? GetStringProperty(string name)
    {
        nint value = new RuntimeObject(GetReflectionObject()).Invoke(name, 0);
        if (value == 0) return null;
        using var root = new RuntimeGcHandle(value, pinned: true);
        return new RuntimeString(root.Target).ToString();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _reflectionMethod.Dispose();
        GC.SuppressFinalize(this);
    }
}
