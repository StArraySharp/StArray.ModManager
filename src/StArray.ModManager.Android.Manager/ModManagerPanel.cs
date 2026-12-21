using StArray.ModManager.Android.Hosting;
using StArray.ModManager.ImGui;

namespace StArray.ModManager.Mobile;

internal sealed class ModManagerPanel(IImGuiModManager manager, float density, int flags = 0)
    : StArray.ModManager.ImGui.ModManagerPanel(manager, density, flags), IAndroidManagerPanel;
