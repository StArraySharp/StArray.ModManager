namespace StArray.ModManager.Runtime;

/// <summary>The source-compatible, graphics-independent portion of the legacy Mod API.</summary>
public interface IModPlugin
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Author { get; }
    string Description { get; }
    IReadOnlyList<string> Dependencies { get; }
    void OnLoad();
    void OnUnload();
}

public interface IContextualModPlugin : IModPlugin
{
    void OnLoad(IModContext context);
}

public interface IModContext
{
    string ModDirectory { get; }
    string DataDirectory { get; }
    IServiceProvider Services { get; }
    T Own<T>(T resource) where T : IDisposable;
}

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ModEntryPointAttribute(Type pluginType) : Attribute
{
    public Type PluginType { get; } = pluginType;
}
