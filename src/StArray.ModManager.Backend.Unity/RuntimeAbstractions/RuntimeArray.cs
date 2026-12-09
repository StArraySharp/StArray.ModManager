using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>Borrowed target-runtime reference array. Array values are read-only through this wrapper.</summary>
public readonly unsafe struct RuntimeArray(nint ptr)
{
    public nint Ptr { get; } = ptr;
    public RuntimeArray(RuntimeObject obj) : this(obj.Ptr) { }
    public bool IsValid => Ptr != 0;
    public int Length => GetLength(Ptr);
    internal static int GetLength(nint array)
    {
        if (array == 0) return 0;
        using var attachment = RuntimeManager.Attach();
        return RuntimeManager.IsIl2Cpp ? checked((int)Il2CppFunctions.il2cpp_array_length(array))
            : checked((int)MonoFunctions.MonoArrayLength(array));
    }
    /// <summary>Borrowed pointer, valid only while the target array is rooted/pinned on an attached thread.</summary>
    public nint DataPtr => Ptr == 0 ? 0 : RuntimeManager.IsIl2Cpp ? GetIl2CppDataPtr(Ptr)
        : MonoFunctions.MonoArrayAddrWithSize(Ptr, nint.Size, 0);
    internal static nint GetIl2CppDataPtr(nint array) => array == 0 ? 0
        : array + checked((int)Il2CppFunctions.il2cpp_array_object_header_size());
    public nint this[int index]
    {
        get
        {
            using var attachment = RuntimeManager.Attach();
            if ((uint)index >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
            return *(nint*)(DataPtr + checked(index * nint.Size));
        }
    }
    public RuntimeObject? GetObject(int index) => this[index] is var value && value != 0 ? new RuntimeObject(value) : null;
    public RuntimeObject?[] ToObjectArray()
    {
        using var attachment = RuntimeManager.Attach();
        var result = new RuntimeObject?[Length];
        for (int i = 0; i < result.Length; i++) result[i] = GetObject(i);
        return result;
    }
    public static RuntimeArray New(nint elementClass, int length) => New(RuntimeManager.GetDomain()
        ?? throw new InvalidOperationException("The target runtime is not ready."), elementClass, length);
    public static RuntimeArray New(IAppDomain domain, nint elementClass, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (elementClass == 0) throw new ArgumentNullException(nameof(elementClass));
        using var attachment = RuntimeManager.Attach();
        return new(domain.NewArray(elementClass, length));
    }
    public static implicit operator RuntimeArray(RuntimeObject obj) => new(obj.Ptr);
    public static implicit operator RuntimeObject(RuntimeArray value) => new(value.Ptr);
}

/// <summary>Read-only blittable target-runtime value array. T must match the target element layout exactly.</summary>
public readonly unsafe struct RuntimeArray<T>(nint ptr) where T : unmanaged
{
    public nint Ptr { get; } = ptr;
    public RuntimeArray(RuntimeObject obj) : this(obj.Ptr) { }
    public RuntimeArray(RuntimeArray array) : this(array.Ptr) { }
    public bool IsValid => Ptr != 0;
    public int Length => RuntimeArray.GetLength(Ptr);
    public T this[int index]
    {
        get
        {
            using var attachment = RuntimeManager.Attach();
            if ((uint)index >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
            nint address = RuntimeManager.IsMono ? MonoFunctions.MonoArrayAddrWithSize(Ptr, sizeof(T), (nuint)index)
                : RuntimeArray.GetIl2CppDataPtr(Ptr) + checked(index * sizeof(T));
            return *(T*)address;
        }
    }
    public T[] ToArray()
    {
        using var attachment = RuntimeManager.Attach();
        var result = new T[Length];
        for (int i = 0; i < result.Length; i++) result[i] = this[i];
        return result;
    }
    public List<T> ToList() => new(ToArray());
    public static implicit operator RuntimeArray<T>(RuntimeObject obj) => new(obj.Ptr);
    public static implicit operator RuntimeObject(RuntimeArray<T> value) => new(value.Ptr);
}
