namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>统一运行时类抽象</summary>
public interface IRuntimeClass
{
    nint Ptr { get; }
    bool IsValid { get; }
    string? Name { get; }
    string? Namespace { get; }
    bool IsValueType { get; }
    int ValueSize { get; }
    /// <summary>Returns the target runtime's System.Type object for this class.</summary>
    nint GetTypeObject();
    IRuntimeMethod? GetMethod(string name, int paramCount);
    IRuntimeMethod? GetMethod(string name, params string[] paramTypes);
    IRuntimeField? GetField(string name);
    nint New();
}
