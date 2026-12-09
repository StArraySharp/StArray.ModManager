using System.Runtime.InteropServices;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Il2Cpp;

internal static class Il2CppMetadata
{
    internal static T Read<T>(nint metadata, Func<T> read)
    {
        if (metadata == 0) throw new InvalidOperationException("The target metadata pointer is null.");
        using var attachment = Il2CppDomain.AttachCurrentThread();
        return read();
    }
    internal static string Text(nint value) => Marshal.PtrToStringUTF8(value) ?? "";
}

/// <summary>Borrowed IL2CPP assembly metadata; target runtime lifetime remains application-owned.</summary>
public unsafe class Il2CppAssembly(nint ptr) : IRuntimeAssembly
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string Name => Il2CppMetadata.Read(Ptr, () => Il2CppMetadata.Text(Il2CppFunctions.il2cpp_image_get_name(
        Il2CppFunctions.il2cpp_assembly_get_image(Ptr))));
    public string? Filename => Il2CppMetadata.Read(Ptr, () => Marshal.PtrToStringUTF8(Il2CppFunctions.il2cpp_image_get_filename(
        Il2CppFunctions.il2cpp_assembly_get_image(Ptr))));

    public Il2CppClass? GetClass(string namespaze, string name)
    {
        ArgumentNullException.ThrowIfNull(namespaze);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Il2CppMetadata.Read(Ptr, () =>
        {
            var image = Il2CppFunctions.il2cpp_assembly_get_image(Ptr);
            if (image == 0) return null;
            // class_from_name only looks up a top-level class. Nested class names require
            // walking the actual metadata; Mono's slash-name convention is not portable.
            var parts = name.Replace("+", "/", StringComparison.Ordinal).Split('/');
            var klass = Il2CppFunctions.il2cpp_class_from_name(image, namespaze, parts[0]);
            for (int i = 1; klass != 0 && i < parts.Length; i++)
            {
                nint iterator = 0;
                nint nested;
                nint found = 0;
                while ((nested = Il2CppFunctions.il2cpp_class_get_nested_types(klass, ref iterator)) != 0)
                    if (Il2CppMetadata.Text(Il2CppFunctions.il2cpp_class_get_name(nested)) == parts[i])
                    { found = nested; break; }
                klass = found;
            }
            return klass == 0 ? null : new Il2CppClass(klass);
        });
    }

    IRuntimeClass? IRuntimeAssembly.GetClass(string namespaze, string name) => GetClass(namespaze, name);
    public static Il2CppAssembly? Get(string name) => (Il2CppAssembly?)Il2CppDomain.Current?.OpenAssembly(name);
}

public unsafe class Il2CppClass(nint ptr) : IRuntimeClass
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string Name => Il2CppMetadata.Read(Ptr, () => Il2CppMetadata.Text(Il2CppFunctions.il2cpp_class_get_name(Ptr)));
    public string Namespace => Il2CppMetadata.Read(Ptr, () => Il2CppMetadata.Text(Il2CppFunctions.il2cpp_class_get_namespace(Ptr)));
    public bool IsValueType => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_class_is_valuetype(Ptr));
    public int ValueSize => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_class_value_size(Ptr, out _));

    public Il2CppMethod? GetMethod(string name, int paramCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (paramCount < -1) throw new ArgumentOutOfRangeException(nameof(paramCount));
        return Il2CppMetadata.Read(Ptr, () =>
        {
            for (nint klass = Ptr; klass != 0; klass = Il2CppFunctions.il2cpp_class_get_parent(klass))
            {
                var method = Il2CppFunctions.il2cpp_class_get_method_from_name(klass, name, paramCount);
                if (method != 0) return new Il2CppMethod(method);
            }
            return null;
        });
    }

    IRuntimeMethod? IRuntimeClass.GetMethod(string name, int paramCount) => GetMethod(name, paramCount);

    public Il2CppMethod? GetMethod(string name, params string[] paramTypes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(paramTypes);
        return Il2CppMetadata.Read(Ptr, () =>
        {
            for (nint klass = Ptr; klass != 0; klass = Il2CppFunctions.il2cpp_class_get_parent(klass))
            {
                nint iterator = 0;
                nint method;
                while ((method = Il2CppFunctions.il2cpp_class_get_methods(klass, ref iterator)) != 0)
                {
                    if (Il2CppMetadata.Text(Il2CppFunctions.il2cpp_method_get_name(method)) != name) continue;
                    uint count = Il2CppFunctions.il2cpp_method_get_param_count(method);
                    if (count != paramTypes.Length) continue;
                    bool match = true;
                    for (uint i = 0; i < count; i++)
                        if (Il2CppFunctions.ReadTypeName(Il2CppFunctions.il2cpp_method_get_param(method, i)) != paramTypes[i])
                        { match = false; break; }
                    if (match) return new Il2CppMethod(method);
                }
            }
            return null;
        });
    }

    IRuntimeMethod? IRuntimeClass.GetMethod(string name, params string[] paramTypes) => GetMethod(name, paramTypes);

    public Il2CppField? GetField(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Il2CppMetadata.Read(Ptr, () =>
        {
            var field = Il2CppFunctions.il2cpp_class_get_field_from_name(Ptr, name);
            return field == 0 ? null : new Il2CppField(field);
        });
    }
    IRuntimeField? IRuntimeClass.GetField(string name) => GetField(name);

    public IEnumerable<Il2CppField> GetFields() => Il2CppMetadata.Read(Ptr, () =>
    {
        var result = new List<Il2CppField>();
        nint iterator = 0;
        nint field;
        while ((field = Il2CppFunctions.il2cpp_class_get_fields(Ptr, ref iterator)) != 0) result.Add(new Il2CppField(field));
        return result;
    });

    public nint GetTypeObject() => Il2CppMetadata.Read(Ptr, () =>
        Il2CppFunctions.il2cpp_type_get_object(Il2CppFunctions.il2cpp_class_get_type(Ptr)));

    /// <summary>Allocate an object without calling a user constructor; invoke .ctor explicitly when required.</summary>
    public nint New() => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_object_new(Ptr));
    public bool IsGeneric => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_class_is_generic(Ptr));
    public bool IsInflated => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_class_is_inflated(Ptr));

    /// <summary>Arbitrary generic construction requires target reflection and an existing AOT instantiation.</summary>
    public static Il2CppClass? GetGeneric(string genericTypeDef, params string[] typeArgs) =>
        throw new NotSupportedException("IL2CPP class_from_name cannot instantiate a generic type from a formatted name. Resolve a closed target type or use target reflection with an available AOT instantiation.");
}

public unsafe class Il2CppMethod(nint ptr) : IRuntimeMethod
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string Name => Il2CppMetadata.Read(Ptr, () => Il2CppMetadata.Text(Il2CppFunctions.il2cpp_method_get_name(Ptr)));
    public bool IsStatic => Il2CppMetadata.Read(Ptr, () =>
    {
        uint implementationFlags = 0;
        return (Il2CppFunctions.il2cpp_method_get_flags(Ptr, ref implementationFlags) & 0x10) != 0;
    });
    public bool IsGeneric => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_method_is_generic(Ptr));
    public nint GetReflectionObject() => Il2CppMetadata.Read(Ptr, () =>
    {
        nint declaringType = Il2CppFunctions.il2cpp_method_get_declaring_type(Ptr);
        return declaringType == 0 ? 0 : Il2CppFunctions.il2cpp_method_get_object(Ptr, declaringType);
    });
    public uint ParamCount => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_method_get_param_count(Ptr));
    public string GetParamName(uint index) => Il2CppMetadata.Read(Ptr, () =>
    {
        if (index >= Il2CppFunctions.il2cpp_method_get_param_count(Ptr)) throw new ArgumentOutOfRangeException(nameof(index));
        return Il2CppMetadata.Text(Il2CppFunctions.il2cpp_method_get_param_name(Ptr, index));
    });
    public string GetParamTypeName(uint index) => Il2CppMetadata.Read(Ptr, () =>
    {
        if (index >= Il2CppFunctions.il2cpp_method_get_param_count(Ptr)) throw new ArgumentOutOfRangeException(nameof(index));
        return Il2CppFunctions.ReadTypeName(Il2CppFunctions.il2cpp_method_get_param(Ptr, index));
    });
    public string ReturnTypeName => Il2CppMetadata.Read(Ptr, () =>
        Il2CppFunctions.ReadTypeName(Il2CppFunctions.il2cpp_method_get_return_type(Ptr)));

    /// <summary>Requires the conventional MethodInfo first-field methodPointer layout of the target Unity version.</summary>
    public nint FunctionPtr => Ptr == 0 ? 0 : Marshal.ReadIntPtr(Ptr);

    /// <summary>Arguments follow runtime_invoke: value arguments point to storage; object arguments are target object pointers.</summary>
    public nint Invoke(nint obj, nint[]? args = null) => Invoke(obj, args.AsSpan());
    internal nint Invoke(nint obj, ReadOnlySpan<nint> args)
    {
        if (Ptr == 0) throw new InvalidOperationException("The target method pointer is null.");
        using var attachment = Il2CppDomain.AttachCurrentThread();
        var result = Il2CppRuntimeApi.Current.RuntimeInvoke(Ptr, obj, args, out var exception);
        if (exception != 0)
            throw Il2CppInvocationException.Create(exception, $"IL2CPP method 0x{Ptr:X} invocation failed");
        return result;
    }
    public nint InvokeStatic(nint[]? args = null) => Invoke(0, args);

    public T InvokeUnbox<T>(nint obj, nint[]? args = null) where T : unmanaged
    {
        using var attachment = Il2CppDomain.AttachCurrentThread();
        nint result = Invoke(obj, args);
        if (result == 0) return default;
        nint unboxed = Il2CppRuntimeApi.Current.ObjectUnbox(result);
        return unboxed == 0 ? default : *(T*)unboxed;
    }
    public T InvokeStaticUnbox<T>(nint[]? args = null) where T : unmanaged => InvokeUnbox<T>(0, args);
}

public unsafe class Il2CppField(nint ptr) : IRuntimeField
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string Name => Il2CppMetadata.Read(Ptr, () => Il2CppMetadata.Text(Il2CppFunctions.il2cpp_field_get_name(Ptr)));
    public uint Offset => Il2CppMetadata.Read(Ptr, () => checked((uint)Il2CppFunctions.il2cpp_field_get_offset(Ptr)));
    public bool IsStatic => Il2CppMetadata.Read(Ptr, () => (Il2CppRuntimeApi.Current.FieldGetFlags(Ptr) & 0x10) != 0);
    public string TypeName => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.ReadTypeName(Il2CppFunctions.il2cpp_field_get_type(Ptr)));

    public T GetValue<T>(nint obj) where T : unmanaged
    {
        using var attachment = Il2CppDomain.AttachCurrentThread();
        var api = Il2CppRuntimeApi.Current;
        ValidateStorage<T>(api);
        bool isStatic = IsStatic;
        if (!isStatic && obj == 0) throw new ArgumentNullException(nameof(obj));
        return api.GetFieldValue<T>(obj, Ptr, isStatic);
    }

    public void SetValue<T>(nint obj, T value) where T : unmanaged
    {
        using var attachment = Il2CppDomain.AttachCurrentThread();
        var api = Il2CppRuntimeApi.Current;
        ValidateStorage<T>(api);
        bool isStatic = IsStatic;
        if (!isStatic && obj == 0) throw new ArgumentNullException(nameof(obj));
        if (api.IsReferenceField(Ptr))
        {
            if (sizeof(T) != nint.Size)
                throw new ArgumentException("An IL2CPP reference field requires a pointer-sized value.", nameof(value));
            if (!isStatic) { api.SetObjectFieldValue(obj, Ptr, *(nint*)&value); return; }
        }
        // The target static setter performs the required GC barrier for static reference fields.
        api.SetFieldValue(obj, Ptr, isStatic, value);
    }
    private void ValidateStorage<T>(IIl2CppRuntimeApi api) where T : unmanaged
    {
        if (Ptr == 0) throw new InvalidOperationException("The target field is null.");
        int size = api.FieldSize(Ptr);
        if (size != sizeof(T))
            throw new ArgumentException($"The target field requires {size} bytes, but {typeof(T).Name} provides {sizeof(T)} bytes.");
    }
    public nint GetObjectValue(nint obj) => Il2CppMetadata.Read(Ptr, () => Il2CppFunctions.il2cpp_field_get_value_object(Ptr, obj));
}
