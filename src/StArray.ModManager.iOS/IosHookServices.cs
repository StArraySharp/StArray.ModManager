using ImGui4NET;
using StArray.ModManager.Backend.Common.Hooks;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Mobile;

// The sample controls its callers. Keep one coordinator across Mod reloads.
// An embedding app with independent native callers must supply its own coordinator.
internal sealed class IosHookServices : IServiceProvider
{
    internal static readonly IosHookServices Instance = new();
    private readonly SeamCooperativeCoordinator _coordinator = new();
    private readonly INativeHookFactory _hooks;

    private IosHookServices() => _hooks = new SeamNativeHookFactory(_coordinator);

    public object? GetService(Type type) =>
        type == typeof(INativeHookFactory) ? _hooks :
        type == typeof(SeamCooperativeCoordinator) || type == typeof(ISeamPatchCoordinator) ? _coordinator : null;
}

internal sealed partial class ModManagement
{
    public void TestNativeHook() => Run(async () =>
    {
        await Task.Run(SeamDiagnostics.VerifyNativeHook);
        Status = $"Seam {Seam.CurrentPlatform}/{Seam.CurrentArchitecture} passed (12 -> 36 -> 12)";
        AddLog(Status);
    });
}

internal sealed partial class ModManagerPanel
{
    partial void DrawPlatformSettings()
    {
        Gui.SeparatorText("Seam");
        Gui.TextWrapped("Tests a private function on a dedicated memory page.");
        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        if (Gui.Button("Test native hook", new ImVec2 { y = 44 }) != 0)
            manager.TestNativeHook();
        Gui.EndDisabled();
    }
}
