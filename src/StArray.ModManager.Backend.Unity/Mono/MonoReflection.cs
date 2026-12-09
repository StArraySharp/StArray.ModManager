using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Mono;

/// <summary>Borrowed runtime metadata. Use GC handles for object references retained across calls.</summary>
public class MonoAssembly(nint ptr) : IRuntimeAssembly
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string? Name { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoImageGetName(MonoFunctions.MonoAssemblyGetImage(Ptr)); } }
    public string? Filename { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoImageGetFilename(MonoFunctions.MonoAssemblyGetImage(Ptr)); } }
    public MonoImage? GetImage()
    {
        using var scope = MonoDomain.AttachCurrent();
        var image = MonoFunctions.MonoAssemblyGetImage(Ptr);
        return image == 0 ? null : new MonoImage(image);
    }
    public MonoClass? GetClass(string namespaze, string name)
    {
        ArgumentNullException.ThrowIfNull(namespaze);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var scope = MonoDomain.AttachCurrent();
        var image = MonoFunctions.MonoAssemblyGetImage(Ptr);
        return image == 0 ? null : MonoClass.FromName(image, namespaze, name);
    }
    IRuntimeClass? IRuntimeAssembly.GetClass(string namespaze, string name) => GetClass(namespaze, name);
    public static MonoAssembly? Get(string name) => MonoDomain.Current?.OpenAssembly(name) as MonoAssembly;
    public static MonoAssembly? LoadFrom(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Get(Path.GetFullPath(path));
    }
}

public class MonoImage(nint ptr)
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string? Name { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoImageGetName(Ptr); } }
    public string? Filename { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoImageGetFilename(Ptr); } }
    public nint Assembly { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoImageGetAssembly(Ptr); } }
}

public unsafe class MonoClass(nint ptr) : IRuntimeClass
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string? Name { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoClassGetName(Ptr); } }
    public string? Namespace { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoClassGetNamespace(Ptr); } }
    public nint Image { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoClassGetImage(Ptr); } }
    public bool IsValueType { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoClassIsValuetype(Ptr); } }
    public int ValueSize
    {
        get
        {
            using var scope = MonoDomain.AttachCurrent();
            return MonoFunctions.MonoClassValueSize(Ptr, out _);
        }
    }
    public nint GetTypeObject()
    {
        using var scope = MonoDomain.AttachCurrent();
        var domain = MonoDomain.Current ?? throw new InvalidOperationException("The Mono domain is not ready.");
        return MonoFunctions.MonoTypeGetObject(domain.Ptr, MonoFunctions.MonoClassGetType(Ptr));
    }

    public MonoMethod? GetMethod(string name, int paramCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (paramCount < -1) throw new ArgumentOutOfRangeException(nameof(paramCount));
        using var scope = MonoDomain.AttachCurrent();
        for (nint klass = Ptr; klass != 0; klass = MonoFunctions.MonoClassGetParent(klass))
        {
            nint method = MonoFunctions.MonoClassGetMethodFromName(klass, name, paramCount);
            if (method != 0) return new MonoMethod(method);
        }
        return null;
    }
    IRuntimeMethod? IRuntimeClass.GetMethod(string name, int paramCount) => GetMethod(name, paramCount);

    public MonoMethod? GetMethod(string name, params string[] paramTypes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(paramTypes);
        using var scope = MonoDomain.AttachCurrent();
        for (nint klass = Ptr; klass != 0; klass = MonoFunctions.MonoClassGetParent(klass))
        {
            nint iterator = 0;
            for (nint method; (method = MonoFunctions.MonoClassGetMethods(klass, ref iterator)) != 0;)
            {
                if (MonoFunctions.MonoMethodGetName(method) != name) continue;
                var signature = MonoFunctions.MonoMethodSignature(method);
                if (signature == 0 || MonoFunctions.MonoSignatureGetParamCount(signature) != paramTypes.Length) continue;
                bool matches = true;
                void* parameterIterator = null;
                for (int index = 0; index < paramTypes.Length; index++)
                {
                    var type = MonoFunctions.MonoSignatureGetParams(signature, ref parameterIterator);
                    if (type == 0 || MonoFunctions.MonoTypeGetName(type) != paramTypes[index]) { matches = false; break; }
                }
                if (matches) return new MonoMethod(method);
            }
        }
        return null;
    }
    IRuntimeMethod? IRuntimeClass.GetMethod(string name, params string[] paramTypes) => GetMethod(name, paramTypes);

    public MonoField? GetField(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var scope = MonoDomain.AttachCurrent();
        var field = MonoFunctions.MonoClassGetFieldFromName(Ptr, name);
        return field == 0 ? null : new MonoField(field, Ptr);
    }
    IRuntimeField? IRuntimeClass.GetField(string name) => GetField(name);

    public IEnumerable<MonoField> GetFields()
    {
        using var scope = MonoDomain.AttachCurrent();
        List<MonoField> fields = [];
        nint iterator = 0;
        for (nint field; (field = MonoFunctions.MonoClassGetFields(Ptr, ref iterator)) != 0;)
            fields.Add(new MonoField(field, Ptr));
        return fields; // Never keep an attachment alive across a deferred enumeration.
    }

    public static MonoClass? FromName(nint image, string namespaze, string name)
    {
        using var scope = MonoDomain.AttachCurrent();
        // Mono's public class-from-name does not reliably parse nested type separators.
        var segments = name.Replace('+', '/').Split('/');
        nint klass = MonoFunctions.MonoClassFromName(image, namespaze, segments[0]);
        for (int index = 1; index < segments.Length && klass != 0; index++)
        {
            void* iterator = null;
            nint found = 0;
            for (_MonoClass* nested; (nested = Methods.mono_class_get_nested_types((_MonoClass*)klass, &iterator)) != null;)
                if (MonoFunctions.MonoClassGetName((nint)nested) == segments[index]) { found = (nint)nested; break; }
            klass = found;
        }
        return klass == 0 ? null : new MonoClass(klass);
    }

    internal static MonoMethod? FromMethodPtr(nint method) => method == 0 ? null : new MonoMethod(method);
    public nint New()
    {
        using var scope = MonoDomain.AttachCurrent();
        return MonoFunctions.MonoObjectNew(MonoDomain.Current!.Ptr, Ptr);
    }
}

public unsafe class MonoMethod(nint ptr) : IRuntimeMethod
{
    public nint Ptr { get; } = ptr;
    public bool IsValid => Ptr != 0;
    public string? Name { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoMethodGetName(Ptr); } }
    public nint FunctionPtr { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoCompileMethod(Ptr); } }
    public nint Signature { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoMethodSignature(Ptr); } }
    public uint ParamCount { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoSignatureGetParamCount(Signature); } }
    public nint ReturnType { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoSignatureGetReturnType(Signature); } }
    public string? ReturnTypeName { get { using var scope = MonoDomain.AttachCurrent(); var type = ReturnType; return type == 0 ? null : MonoFunctions.MonoTypeGetName(type); } }
    public bool IsStatic { get { using var scope = MonoDomain.AttachCurrent(); return (MonoFunctions.MonoMethodGetFlags(Ptr) & 0x10) != 0; } }
    public bool IsGeneric
    {
        get
        {
            using var scope = MonoDomain.AttachCurrent();
            nint reflectionMethod = GetReflectionObject();
            if (reflectionMethod == 0) return false;
            using var root = new RuntimeGcHandle(reflectionMethod, pinned: true);
            return new RuntimeObject(root.Target).InvokeUnbox<byte>("get_IsGenericMethod") != 0;
        }
    }

    public nint GetReflectionObject()
    {
        using var scope = MonoDomain.AttachCurrent();
        var domain = MonoDomain.Current ?? throw new InvalidOperationException("The Mono domain is not ready.");
        return MonoFunctions.MonoMethodGetObject(domain.Ptr, Ptr, MonoFunctions.MonoMethodGetClass(Ptr));
    }

    /// <summary>Values are addresses of value arguments, or object pointers for reference arguments.</summary>
    public nint Invoke(nint obj, nint[]? args = null) => Invoke(obj, args.AsSpan());

    internal nint Invoke(nint obj, ReadOnlySpan<nint> args)
    {
        if (Ptr == 0) throw new InvalidOperationException("A method pointer is required.");
        using var scope = MonoDomain.AttachCurrent();
        var result = MonoRuntimeApi.Current.RuntimeInvoke(Ptr, obj, args, out var exception);
        if (exception != 0) throw MonoInvocationException.Create(exception, Ptr);
        return result;
    }

    public nint InvokeStatic(nint[]? args = null) => Invoke(0, args);
    public T InvokeUnbox<T>(nint obj, nint[]? args = null) where T : unmanaged
    {
        using var scope = MonoDomain.AttachCurrent();
        var result = Invoke(obj, args);
        if (result == 0) return default;
        var data = MonoRuntimeApi.Current.ObjectUnbox(result);
        return data == 0 ? default : *(T*)data;
    }
    public T InvokeStaticUnbox<T>(nint[]? args = null) where T : unmanaged => InvokeUnbox<T>(0, args);

    public void InvokeConstructor(nint obj)
    {
        if (obj == 0) throw new ArgumentException("A constructor requires an object.", nameof(obj));
        using var scope = MonoDomain.AttachCurrent();
        var klass = MonoFunctions.MonoObjectGetClass(obj);
        var constructor = MonoFunctions.MonoClassGetMethodFromName(klass, ".ctor", 0);
        if (constructor == 0) throw new MissingMethodException("The target has no parameterless constructor.");
        new MonoMethod(constructor).Invoke(obj);
    }
}

public unsafe class MonoField(nint ptr, nint klass = 0) : IRuntimeField
{
    public nint Ptr { get; } = ptr;
    public nint Klass { get; } = klass;
    public bool IsValid => Ptr != 0;
    public string? Name { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoFieldGetName(Ptr); } }
    public uint Offset { get { using var scope = MonoDomain.AttachCurrent(); return MonoFunctions.MonoFieldGetOffset(Ptr); } }
    public bool IsStatic { get { using var scope = MonoDomain.AttachCurrent(); return (MonoRuntimeApi.Current.FieldGetFlags(Ptr) & 0x10) != 0; } }
    public string? TypeName { get { using var scope = MonoDomain.AttachCurrent(); var type = MonoFunctions.MonoFieldGetType(Ptr); return type == 0 ? null : MonoFunctions.MonoTypeGetName(type); } }

    private nint StaticVtable(IMonoRuntimeApi api)
    {
        var parent = api.FieldGetParent(Ptr);
        if (parent == 0) parent = Klass;
        if (parent == 0) throw new InvalidOperationException("A static field requires a declaring class.");
        var vtable = api.ClassVtable(MonoDomain.Current!.Ptr, parent);
        return vtable == 0 ? throw new InvalidOperationException("Mono could not resolve the declaring class vtable.") : vtable;
    }

    private void ValidateStorage<T>(IMonoRuntimeApi api) where T : unmanaged
    {
        int size = api.FieldSize(Ptr);
        if (size != sizeof(T)) throw new ArgumentException($"Mono field storage is {size} byte(s), but {typeof(T).Name} is {sizeof(T)} byte(s).");
    }

    public T GetValue<T>(nint obj) where T : unmanaged
    {
        using var scope = MonoDomain.AttachCurrent();
        var api = MonoRuntimeApi.Current;
        ValidateStorage<T>(api);
        T value = default;
        if ((api.FieldGetFlags(Ptr) & 0x10) != 0) api.FieldStaticGetValue(StaticVtable(api), Ptr, (nint)(&value));
        else
        {
            if (obj == 0) throw new ArgumentException("An instance field requires an object.", nameof(obj));
            api.FieldGetValue(obj, Ptr, (nint)(&value));
        }
        return value;
    }

    public void SetValue<T>(nint obj, T value) where T : unmanaged
    {
        using var scope = MonoDomain.AttachCurrent();
        var api = MonoRuntimeApi.Current;
        ValidateStorage<T>(api);
        // Unlike IL2CPP's field_set_value, Mono's public field setters expect the actual
        // MonoObject* for reference fields, and a storage address for value-type fields.
        // Both public setters perform the target runtime's required write barrier.
        bool reference = api.IsReferenceField(Ptr);
        if (reference && sizeof(T) != nint.Size)
            throw new ArgumentException("A Mono reference field requires a pointer-sized object reference.", nameof(value));
        nint nativeValue = reference ? *(nint*)&value : (nint)(&value);
        if ((api.FieldGetFlags(Ptr) & 0x10) != 0) api.FieldStaticSetValue(StaticVtable(api), Ptr, nativeValue);
        else
        {
            if (obj == 0) throw new ArgumentException("An instance field requires an object.", nameof(obj));
            api.FieldSetValue(obj, Ptr, nativeValue);
        }
    }
}
