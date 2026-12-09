using StArray.ModManager.Runtime;

[assembly: ModEntryPoint(typeof(CrossPlatformMod.Plugin))]

namespace CrossPlatformMod;

public sealed class Plugin : IContextualModPlugin
{
    public string Id => "example.cross-platform";
    public string Name => "Cross-platform Mod";
    public string Version => "1.0.0";
    public string Author => "StArray";
    public string Description => "Calls platform APIs and writes the results to the Mod data directory.";
    public IReadOnlyList<string> Dependencies => [];

    public void OnLoad() { }

    public void OnLoad(IModContext context)
    {
        var report = Platform.Read(context);
        Directory.CreateDirectory(context.DataDirectory);
        File.WriteAllText(Path.Combine(context.DataDirectory, "platform.txt"), report);
#if ANDROID
        Platform.RegisterClickExample(context);
#endif
    }

    public void OnUnload() { }
}
