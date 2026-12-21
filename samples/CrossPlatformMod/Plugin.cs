using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using ImGui4NET;
using StArray.ModManager.Runtime;

[assembly: ModEntryPoint(typeof(CrossPlatformMod.Plugin))]

namespace CrossPlatformMod;

public sealed partial class Plugin : IContextualModPlugin, IPersistentModSettings
{
    private bool _writeReport = true;
    private float _multiplier = 1;
    private int _sampleCount = 3;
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
        if (_writeReport) File.WriteAllText(Path.Combine(context.DataDirectory, "platform.txt"), report);
#if ANDROID
        Android.Util.Log.Info("CrossPlatformMod", report);
        Platform.RegisterClickExample(context);
#endif
    }

    public void OnUnload() { }

    public unsafe void OnGui()
    {
        ImGui.TextUnformatted("Cross-platform Mod 示例设置");
        ImGui.Checkbox("写入平台报告", ref _writeReport);
        ImGui.SliderFloat("倍率", ref _multiplier, 0.1f, 3f, "%.1fx");
        ImGui.SliderInt("示例数量", ref _sampleCount, 1, 10);
        ImGui.TextDisabled("这些设置由 Mod 自己保存。");
    }

    public void LoadSettings(Stream input)
    {
        var settings = JsonSerializer.Deserialize<Settings>(input);
        if (settings is null) return;
        _writeReport = settings.WriteReport;
        _multiplier = Math.Clamp(settings.Multiplier, 0.1f, 3f);
        _sampleCount = Math.Clamp(settings.SampleCount, 1, 10);
    }

    public void SaveSettings(Stream output) => JsonSerializer.Serialize(output,
        new Settings(_writeReport, _multiplier, _sampleCount));

    private sealed record Settings(bool WriteReport, float Multiplier, int SampleCount);

    [LibraryImport("crossplatformmod_native", EntryPoint = "crossplatformmod_add")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int Add(int left, int right);
}
