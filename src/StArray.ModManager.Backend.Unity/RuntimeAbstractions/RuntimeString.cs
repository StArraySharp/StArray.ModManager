using System.Runtime.InteropServices;
using StArray.ModManager.Il2Cpp;
using StArray.ModManager.Mono;

namespace StArray.ModManager.RuntimeAbstractions;

public readonly unsafe struct RuntimeString(nint ptr)
{
    public nint Ptr { get; } = ptr;
    public RuntimeString(RuntimeObject obj) : this(obj.Ptr) { }
    public bool IsValid => Ptr != 0;
    public int Length
    {
        get
        {
            if (Ptr == 0) return 0;
            using var attachment = RuntimeManager.Attach();
            return RuntimeManager.IsIl2Cpp ? Il2CppFunctions.il2cpp_string_length(Ptr) : MonoFunctions.MonoStringLength(Ptr);
        }
    }
    /// <summary>Borrowed character pointer; the caller must root/pin the string and remain attached.</summary>
    public char* Chars => Ptr == 0 ? null : RuntimeManager.IsIl2Cpp
        ? Il2CppFunctions.il2cpp_string_chars(Ptr) : MonoFunctions.MonoStringChars(Ptr);
    public override string ToString()
    {
        if (Ptr == 0) return "";
        using var attachment = RuntimeManager.Attach();
        return Marshal.PtrToStringUni((nint)Chars, Length) ?? "";
    }
    public static RuntimeString New(string value) => New(RuntimeManager.GetDomain()
        ?? throw new InvalidOperationException("The target runtime domain is not ready."), value);
    public static RuntimeString New(IAppDomain domain, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var attachment = RuntimeManager.Attach();
        return new(domain.NewString(value));
    }
    public static implicit operator string(RuntimeString value) => value.ToString();
    public static implicit operator RuntimeString(RuntimeObject value) => new(value.Ptr);
    public static implicit operator RuntimeObject(RuntimeString value) => new(value.Ptr);
}
