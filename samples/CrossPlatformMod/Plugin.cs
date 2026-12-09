using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StArray.ModManager.Runtime;

[assembly: ModEntryPoint(typeof(CrossPlatformMod.Plugin))]

namespace CrossPlatformMod;

public sealed partial class Plugin : IContextualModPlugin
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
        var report = Platform.Read(context) + Environment.NewLine + $"Native library: 19 + 23 = {Add(19, 23)}";
        Directory.CreateDirectory(context.DataDirectory);
        File.WriteAllText(Path.Combine(context.DataDirectory, "platform.txt"), report);
#if ANDROID
        Android.Util.Log.Info("CrossPlatformMod", report);
        Platform.RegisterClickExample(context);
#endif
    }

    public void OnUnload() { }

    [LibraryImport("crossplatformmod_native", EntryPoint = "crossplatformmod_add")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int Add(int left, int right);
}
