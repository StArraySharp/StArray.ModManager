using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>Constructs generic metadata through the target runtime's own reflection implementation.</summary>
internal static unsafe class UnityGenericReflection
{
    internal static IRuntimeClass MakeGenericType(IRuntimeClass definition, IRuntimeClass[] arguments)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ValidateArguments(arguments);
        using var attachment = RuntimeManager.Attach();

        nint definitionType = definition.GetTypeObject();
        if (definitionType == 0) throw new TypeLoadException($"Could not obtain the target System.Type for '{definition.Name}'.");
        using var definitionRoot = new RuntimeGcHandle(definitionType, pinned: true);
        using var argumentsRoot = CreateTypeArgumentsArray(arguments);
        nint constructedType = new RuntimeObject(definitionRoot.Target)
            .Invoke("MakeGenericType", 1, [argumentsRoot.Target]);
        if (constructedType == 0) throw new TypeLoadException($"The target runtime returned null while closing '{definition.Name}'.");
        using var constructedRoot = new RuntimeGcHandle(constructedType, pinned: true);
        return ClassFromSystemType(constructedRoot.Target);
    }

    internal static IRuntimeMethod MakeGenericMethod(IRuntimeMethod definition, IRuntimeClass[] arguments)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ValidateArguments(arguments);
        using var attachment = RuntimeManager.Attach();

        nint reflectionMethod = definition.GetReflectionObject();
        if (reflectionMethod == 0) throw new MissingMethodException($"Could not obtain target reflection metadata for '{definition.Name}'.");
        using var methodRoot = new RuntimeGcHandle(reflectionMethod, pinned: true);
        using var argumentsRoot = CreateTypeArgumentsArray(arguments);
        nint closedReflectionMethod = new RuntimeObject(methodRoot.Target)
            .Invoke("MakeGenericMethod", 1, [argumentsRoot.Target]);
        if (closedReflectionMethod == 0) throw new MissingMethodException($"The target runtime returned null while closing '{definition.Name}'.");
        using var closedMethodRoot = new RuntimeGcHandle(closedReflectionMethod, pinned: true);

        return new RuntimeReflectionMethod(closedMethodRoot.Target);
    }

    private static RuntimeGcHandle CreateTypeArgumentsArray(IRuntimeClass[] arguments)
    {
        var typeObjects = new nint[arguments.Length];
        var roots = new RuntimeGcHandle[arguments.Length];
        int rooted = 0;
        try
        {
            for (int i = 0; i < arguments.Length; i++)
            {
                var argument = arguments[i] ?? throw new ArgumentException($"Generic argument {i} is null.", nameof(arguments));
                if (!argument.IsValid) throw new ArgumentException($"Generic argument {i} has invalid target metadata.", nameof(arguments));
                nint typeObject = argument.GetTypeObject();
                if (typeObject == 0) throw new TypeLoadException($"Could not obtain a target System.Type for generic argument '{argument.Name}'.");
                roots[i] = new RuntimeGcHandle(typeObject, pinned: true);
                rooted++;
                typeObjects[i] = roots[i].Target;
            }

            // Runtime Type implementations are subclasses of System.Type. Their array is
            // covariant to Type[], which lets us avoid hard-coding corlib assembly names.
            var typeClass = RuntimeManager.GetObjectClass(typeObjects[0])
                ?? throw new TypeLoadException("The target System.Type object has no runtime class.");
            var domain = RuntimeManager.GetDomain()
                ?? throw new InvalidOperationException("The target runtime domain is not ready.");
            nint array = domain.NewArray(typeClass.Ptr, arguments.Length);
            if (array == 0) throw new OutOfMemoryException("The target runtime could not allocate its generic argument array.");
            var result = new RuntimeGcHandle(array, pinned: true);
            try
            {
                for (int i = 0; i < typeObjects.Length; i++)
                    SetReferenceArrayElement(result.Target, i, roots[i].Target);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
        finally
        {
            for (int i = rooted - 1; i >= 0; i--) roots[i].Dispose();
        }
    }

    internal static void SetReferenceArrayElement(nint array, int index, nint value)
    {
        if (RuntimeManager.IsIl2Cpp)
        {
            nint slot = RuntimeArray.GetIl2CppDataPtr(array) + checked(index * nint.Size);
            Il2CppFunctions.il2cpp_gc_wbarrier_set_field(array, slot, value);
        }
        else
        {
            nint slot = MonoFunctions.MonoArrayAddrWithSize(array, nint.Size, checked((nuint)index));
            Methods.mono_gc_wbarrier_set_arrayref((_MonoArray*)array, (void*)slot, (_MonoObject*)value);
        }
    }

    internal static IRuntimeClass ClassFromSystemType(nint typeObject)
    {
        nint klass = RuntimeManager.IsIl2Cpp
            ? Il2CppFunctions.il2cpp_class_from_system_type(typeObject)
            : MonoFunctions.MonoTypeGetClass(MonoFunctions.MonoReflectionTypeGetType(typeObject));
        if (klass == 0) throw new TypeLoadException("The target runtime could not resolve the constructed System.Type.");
        return RuntimeManager.IsIl2Cpp ? new Il2CppClass(klass) : new MonoClass(klass);
    }

    private static void ValidateArguments(IRuntimeClass[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length == 0) throw new ArgumentException("At least one target generic argument is required.", nameof(arguments));
    }
}
