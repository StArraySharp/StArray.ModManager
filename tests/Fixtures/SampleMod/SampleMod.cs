using StArray.ModManager.Runtime;

[assembly: ModEntryPoint(typeof(SampleMod.Plugin))]

namespace SampleMod;

public sealed class Plugin : IContextualModPlugin
{
    public string Id => "sample";
    public string Name => "Example Mod";
    public string Version => "1.0.0";
    public string Author => "Tests";
    public string Description => "Tests collectible loading through shared contracts.";
    public IReadOnlyList<string> Dependencies => [];
    private string? _path;
    public void OnLoad() => throw new InvalidOperationException("The contextual overload must be used.");
    public void OnLoad(IModContext context)
    {
        Directory.CreateDirectory(context.DataDirectory);
        _path = Path.Combine(context.DataDirectory, "lifecycle.txt");
        File.WriteAllText(_path, "loaded");
    }
    public void OnUnload() => File.AppendAllText(_path!, "|unloaded");
}
