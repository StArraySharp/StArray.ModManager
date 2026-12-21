using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;

namespace StArray.ModManager.ImGui;

public sealed record ImGuiLogEntry(DateTime Time, string Message, bool IsError);

public interface IImGuiModManager
{
    string DirectoryPath { get; }
    IReadOnlyList<ModCandidate> Packages { get; }
    IReadOnlyList<ModSnapshot> Loaded { get; }
    HostState State { get; }
    bool Busy { get; }
    string? Status { get; }
    bool StatusIsError { get; }
    float UiScale { get; set; }
    float FontScale { get; set; }
    float ScrollbarWidth { get; set; }
    float GrabSize { get; set; }
    IReadOnlyList<ImGuiLogEntry> Messages { get; }
    void Start();
    void Stop();
    void Rescan();
    void Import();
    string Key(ModCandidate package);
    bool IsEnabled(ModCandidate package);
    void ClearStatus();
    bool DrawModSettings(string modId);
    void SaveModSettings(ModSnapshot mod);
    void SetEnabled(ModCandidate package, bool enabled);
    void ClearLog();
    void SaveSettings();
}
