namespace StArray.ModManager.Backend.Common.Hooks;

/// <summary>A disabled detour is created before its original delegate is published.</summary>
public interface INativeHookFactory
{
    INativeHook<T> Create<T>(nint target, T detour) where T : Delegate;
}

/// <summary>Owner must keep this handle alive while native code can call the detour.</summary>
public interface INativeHook<out T> : IDisposable where T : Delegate
{
    T Original { get; }
    void Enable();
    void Disable();
}
