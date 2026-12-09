using System.Runtime.InteropServices;

namespace StArray.ModManager.Mono;

internal interface IMonoRuntimeApi
{
    nint DomainGet();
    nint ThreadCurrent();
    nint ThreadAttach(nint domain);
    void ThreadDetach(nint thread);
    nint ObjectUnbox(nint obj);
    nint StringNew(nint domain, string value);
    nint RuntimeInvoke(nint method, nint obj, ReadOnlySpan<nint> arguments, out nint exception);
    string FormatException(nint exception);
    uint FieldGetFlags(nint field);
    int FieldSize(nint field);
    bool IsReferenceField(nint field);
    nint FieldGetParent(nint field);
    nint ClassVtable(nint domain, nint klass);
    void FieldGetValue(nint obj, nint field, nint storage);
    void FieldSetValue(nint obj, nint field, nint value);
    void FieldStaticGetValue(nint vtable, nint field, nint storage);
    void FieldStaticSetValue(nint vtable, nint field, nint value);
}

internal static class MonoRuntimeApi
{
    private static IMonoRuntimeApi _current = new NativeMonoRuntimeApi();
    internal static IMonoRuntimeApi Current => Volatile.Read(ref _current);

    internal static IDisposable OverrideForTesting(IMonoRuntimeApi replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var previous = Interlocked.Exchange(ref _current, replacement);
        MonoDomain.ResetCachedState();
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(IMonoRuntimeApi previous) : IDisposable
    {
        private IMonoRuntimeApi? _previous = previous;
        public void Dispose()
        {
            var api = Interlocked.Exchange(ref _previous, null);
            if (api is null) return;
            Interlocked.Exchange(ref _current, api);
            MonoDomain.ResetCachedState();
        }
    }
}

internal sealed unsafe class NativeMonoRuntimeApi : IMonoRuntimeApi
{
    public nint DomainGet() => MonoFunctions.MonoGetRootDomain();
    public nint ThreadCurrent() => MonoFunctions.MonoThreadCurrent();
    public nint ThreadAttach(nint domain) => MonoFunctions.MonoThreadAttach(domain);
    public void ThreadDetach(nint thread) => MonoFunctions.MonoThreadDetach(thread);
    public nint ObjectUnbox(nint obj) => MonoFunctions.MonoObjectUnbox(obj);
    public nint StringNew(nint domain, string value) => MonoFunctions.MonoStringNewUtf16(domain, value);
    public uint FieldGetFlags(nint field) => MonoFunctions.MonoFieldGetFlags(field);
    public int FieldSize(nint field)
    {
        var type = Methods.mono_field_get_type((_MonoClassField*)field);
        int alignment;
        return type == null ? 0 : Methods.mono_type_size(type, &alignment);
    }
    public nint FieldGetParent(nint field) => MonoFunctions.MonoFieldGetParent(field);
    public nint ClassVtable(nint domain, nint klass) => MonoFunctions.MonoClassVtable(domain, klass);
    public void FieldGetValue(nint obj, nint field, nint storage) => MonoFunctions.MonoFieldGetValue(obj, field, storage);
    public void FieldSetValue(nint obj, nint field, nint value) => MonoFunctions.MonoFieldSetValue(obj, field, value);
    public void FieldStaticGetValue(nint vtable, nint field, nint storage) => MonoFunctions.MonoFieldStaticGetValue(vtable, field, storage);
    public void FieldStaticSetValue(nint vtable, nint field, nint value) => MonoFunctions.MonoFieldStaticSetValue(vtable, field, value);

    public bool IsReferenceField(nint field)
    {
        var type = MonoFunctions.MonoFieldGetType(field);
        if (type == 0) return false;
        int code = MonoFunctions.MonoTypeGetType(type);
        if (IsDirectReferenceType(code)) return true;
        if (code is not (0x13 or 0x15 or 0x1e)) return false;
        var klass = MonoFunctions.MonoTypeGetClass(type);
        return klass != 0 && !MonoFunctions.MonoClassIsValuetype(klass);
    }

    internal static bool IsDirectReferenceType(int typeCode) => typeCode is 0x0e or 0x12 or 0x14 or 0x1c or 0x1d;

    public nint RuntimeInvoke(nint method, nint obj, ReadOnlySpan<nint> arguments, out nint exception)
    {
        fixed (nint* values = arguments)
        fixed (nint* error = &exception)
        {
            exception = 0;
            return (nint)Methods.mono_runtime_invoke((_MonoMethod*)method, (void*)obj, (void**)values, (_MonoObject**)error);
        }
    }

    public string FormatException(nint exception)
    {
        uint root = MonoFunctions.MonoGCHandleNew(exception, pinned: false);
        if (root == 0) return "Mono exception (could not allocate a temporary GC root)";
        try
        {
            var target = (_MonoObject*)MonoFunctions.MonoGCHandleGetTarget(root);
            _MonoObject* formattingError = null;
            var text = Methods.mono_object_to_string(target, &formattingError);
            return formattingError == null && text != null
                ? MonoFunctions.MonoStringToUTF8((nint)text) ?? "Mono exception"
                : "Mono exception (exception.ToString failed)";
        }
        finally { MonoFunctions.MonoGCHandleFree(root); }
    }
}
