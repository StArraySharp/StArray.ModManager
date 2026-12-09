namespace StArray.ModManager.Backend.Common.Hooks;

/// <summary>Resolves native entry points for methods in a host-provided scripting runtime.</summary>
public interface IUnmanagedHookResolver
{
    nint Resolve(string assembly, string @namespace, string type, string method,
        int parameterCount, string[]? parameterTypeNames);
}
