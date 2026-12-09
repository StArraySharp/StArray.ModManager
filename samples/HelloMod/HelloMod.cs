using StArray.ModManager.Runtime;

[assembly: ModEntryPoint(typeof(HelloMod.Plugin))]

namespace HelloMod;

public sealed class Plugin : IContextualModPlugin
{
    public string Id => "example.hello";
    public string Name => "Hello Mod";
    public string Version => "1.0.0";
    public string Author => "StArray";
    public string Description => "A graphics-independent embedded Mod.";
    public IReadOnlyList<string> Dependencies => [];
    private StreamWriter? _log;
    public void OnLoad() { }
    public void OnLoad(IModContext context)
    {
        Directory.CreateDirectory(context.DataDirectory);
        _log = context.Own(new StreamWriter(Path.Combine(context.DataDirectory, "hello.txt"), append: true));
        _log.WriteLine("Hello from a Mod in its own collectible load context.");
    }
    public void OnUnload() => _log?.WriteLine("Goodbye. The Host will now release the owned writer.");
}
