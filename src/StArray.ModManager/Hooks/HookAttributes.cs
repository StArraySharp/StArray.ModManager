using System.Runtime.InteropServices;

namespace StArray.ModManager.Hooks;

[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeHookAttribute : Attribute
{
    public string? Library { get; }
    public string? Symbol { get; }
    public long RVA { get; }
    public string? ResolverMethod { get; }
    public CallingConvention Convention { get; set; } = CallingConvention.StdCall;
    public bool Enabled { get; set; } = true;

    public NativeHookAttribute(string library, string symbol) { Library = library; Symbol = symbol; }
    public NativeHookAttribute(string library, long rva) { Library = library; RVA = rva; }
    public NativeHookAttribute(string symbolResolver) => ResolverMethod = symbolResolver;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class UnmanagedHookAttribute : Attribute
{
    public string AssemblyName { get; }
    public string? Namespace { get; set; }
    public string ClassName { get; }
    public string MethodName { get; }
    public int ParameterCount { get; set; } = -1;
    public string[]? ParameterTypeNames { get; set; }
    public CallingConvention Convention { get; set; } = CallingConvention.Cdecl;
    public bool Enabled { get; set; } = true;

    public UnmanagedHookAttribute(string assembly, string className, string methodName)
    { AssemblyName = assembly; ClassName = className; MethodName = methodName; }

    public UnmanagedHookAttribute(string assembly, string ns, string className, string methodName)
        : this(assembly, className, methodName) => Namespace = ns;
}
