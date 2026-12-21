using System.Runtime.InteropServices;
using StArray.ModManager.ImGui;
using StArray.ModManager.Mobile;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Samples.ExistingImGui;

/// <summary>One instance per host-owned ImGui context. Attach before its first NewFrame.</summary>
public sealed class ModManagerImGuiPanel : IAsyncDisposable
{
    private readonly ModManagement _manager;
    private readonly ModManagerPanel _panel;
    private readonly nint _context;
    private readonly nint _previousIni;
    private nint _ini;

    public unsafe ModManagerImGuiPanel(string root, string stateDirectory, string imGuiDirectory,
        IServiceProvider? services = null)
    {
        _context = (nint)Gui.GetCurrentContext();
        if (_context == 0) throw new InvalidOperationException("Select an ImGui context before attaching the panel.");
        _manager = new(Path.GetFullPath(root), Path.GetFullPath(stateDirectory), services);
        _panel = new(_manager, 1);
        IniFilePath = Path.Combine(Directory.CreateDirectory(imGuiDirectory).FullName, "imgui.ini");
        _panel.InitializeStyle();
        var io = Gui.GetIO();
        _previousIni = (nint)io->IniFilename;
        _ini = Marshal.StringToCoTaskMemUTF8(IniFilePath);
        io->IniFilename = (sbyte*)_ini;
        _manager.Initialize();
    }

    public string IniFilePath { get; }
    public IImGuiModManager Manager => _manager;

    /// <summary>Draw between NewFrame and Render. Return a DLL path or null from the host picker.</summary>
    public void Draw(Func<string?> pickMod)
    {
        ObjectDisposedException.ThrowIf(_ini == 0, this);
        CheckContext();
        _panel.Draw();
        if (!_manager.PickRequested) return;
        _manager.PickRequested = false;
        if (pickMod() is { } path) _manager.Install(path);
    }

    private unsafe void CheckContext()
    {
        if ((nint)Gui.GetCurrentContext() != _context)
            throw new InvalidOperationException("Select the panel's original ImGui context.");
    }

    /// <summary>Call after the last Render and before destroying the context.</summary>
    public unsafe ValueTask DisposeAsync()
    {
        if (_ini == 0) return ValueTask.CompletedTask;
        CheckContext();
        var io = Gui.GetIO();
        if ((nint)io->IniFilename == _ini)
        {
            Gui.SaveIniSettingsToDisk(IniFilePath);
            io->IniFilename = (sbyte*)_previousIni;
        }
        Marshal.FreeCoTaskMem(_ini);
        _ini = 0;
        return _manager.DisposeAsync();
    }
}
