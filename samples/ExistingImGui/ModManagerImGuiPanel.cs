using StArray.ModManager.Hosting;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Samples.ExistingImGui;

/// <summary>Draws a read-only ModManager panel inside the caller's active ImGui frame.</summary>
public static class ModManagerImGuiPanel
{
    /// <remarks>
    /// The caller owns ImGui context selection, NewFrame/Render, the graphics backend,
    /// input routing, and thread synchronization. This method only emits widgets.
    /// </remarks>
    public static void Draw(ModManagerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (Gui.Begin("Mod Manager") == 0)
        {
            Gui.End();
            return;
        }

        Gui.TextUnformatted($"Host: {host.State}");
        Gui.TextUnformatted($"Loaded Mods: {host.Mods.Count}");
        foreach (var mod in host.Mods)
            Gui.TextUnformatted($"{mod.Name}  {mod.Version}  ({mod.Id})");
        Gui.End();
    }
}
