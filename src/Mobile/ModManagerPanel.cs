using System.Text;
using ImGui4NET;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Mobile;

internal sealed partial class ModManagerPanel(ModManagement manager, float density, int flags = 0)
{
    private static readonly ImVec4 Accent = Color(0xABA8FF);
    private static readonly ImVec4 Muted = Color(0xA8AEC9);
    private static readonly ImVec4 Warning = Color(0xFFD285);
    private static readonly ImVec4 Error = Color(0xFF969C);
    private string? _selectedEntry;
    private string? _settingsModId;
    private bool _openSettings;
    private readonly byte[] _searchBuffer = new byte[256];
    private string _search = "";

    public unsafe void InitializeStyle()
    {
        var style = Gui.GetStyle();
        style->WindowPadding = new ImVec2 { x = 14, y = 12 };
        style->FramePadding = new ImVec2 { x = 9, y = 12 };
        style->CellPadding = new ImVec2 { x = 8, y = 5 };
        style->ItemSpacing = new ImVec2 { x = 8, y = 9 };
        style->WindowRounding = 12;
        style->FrameRounding = style->TabRounding = 7;
        style->ChildRounding = style->GrabRounding = 6;
        style->WindowTitleAlign = new ImVec2 { x = 0.5f, y = 0.5f };
        ImGuiStyle.ScaleAllSizes(style, density);

        style->Colors[(int)ImGuiCol.ImGuiCol_Text] = Color(0xEDF3F7);
        style->Colors[(int)ImGuiCol.ImGuiCol_TextDisabled] = Muted;
        style->Colors[(int)ImGuiCol.ImGuiCol_WindowBg] = Color(0x171A2C, 0.98f);
        style->Colors[(int)ImGuiCol.ImGuiCol_ChildBg] = Color(0x121526);
        style->Colors[(int)ImGuiCol.ImGuiCol_Border] = Color(0x414764);
        style->Colors[(int)ImGuiCol.ImGuiCol_TitleBg] = Color(0x222740);
        style->Colors[(int)ImGuiCol.ImGuiCol_TitleBgActive] = Color(0x2D3358);
        style->Colors[(int)ImGuiCol.ImGuiCol_TitleBgCollapsed] = Color(0x2D3358, 0.96f);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBg] = Color(0x2A304A);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBgHovered] = Color(0x393F62);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBgActive] = Color(0x464C79);
        style->Colors[(int)ImGuiCol.ImGuiCol_Button] = Color(0x303653);
        style->Colors[(int)ImGuiCol.ImGuiCol_ButtonHovered] = Color(0x444B73);
        style->Colors[(int)ImGuiCol.ImGuiCol_ButtonActive] = Color(0x535A8B);
        style->Colors[(int)ImGuiCol.ImGuiCol_Tab] = Color(0x242942);
        style->Colors[(int)ImGuiCol.ImGuiCol_TabHovered] = Color(0x3E4570);
        style->Colors[(int)ImGuiCol.ImGuiCol_TabSelected] = Color(0x353C64);
        style->Colors[(int)ImGuiCol.ImGuiCol_TabSelectedOverline] = Accent;
        style->Colors[(int)ImGuiCol.ImGuiCol_CheckMark] = Accent;
        style->Colors[(int)ImGuiCol.ImGuiCol_SliderGrab] = Accent;
        style->Colors[(int)ImGuiCol.ImGuiCol_SliderGrabActive] = Color(0xC6C3FF);
        style->Colors[(int)ImGuiCol.ImGuiCol_Header] = Color(0x323A63);
        style->Colors[(int)ImGuiCol.ImGuiCol_HeaderHovered] = Color(0x424B7A);
        style->Colors[(int)ImGuiCol.ImGuiCol_HeaderActive] = Color(0x535A8B);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableHeaderBg] = Color(0x292F4D);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableRowBgAlt] = Color(0x20253B);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableBorderLight] = Color(0x373D59);
        style->Colors[(int)ImGuiCol.ImGuiCol_Separator] = Color(0x414764);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrab] = Color(0x58638A);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrabHovered] = Color(0x737EAD);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrabActive] = Accent;
    }

    public unsafe void Draw()
    {
        var style = Gui.GetStyle();
        style->FontScaleDpi = density * manager.UiScale;
        style->ScrollbarSize = manager.ScrollbarWidth * density;
        style->GrabMinSize = manager.GrabSize * density;

        if (Gui.Begin("Mod Manager", flags) != 0)
        {
            DrawStatus();
            if (Gui.BeginTabBar("Manager") != 0)
            {
                if (Gui.BeginTabItem("Mod List") != 0)
                {
                    DrawMods();
                    Gui.EndTabItem();
                }
                if (Gui.BeginTabItem("Console") != 0)
                {
                    DrawConsole();
                    Gui.EndTabItem();
                }
                Gui.EndTabBar();
            }
        }
        DrawModSettings();
        Gui.End();
    }

    private void DrawStatus()
    {
        var state = manager.State;
        var tint = manager.Busy ? Warning : state switch
        {
            HostState.Running => Accent,
            HostState.Faulted => Error,
            _ => Muted
        };
        Gui.TextColored(tint, "Host: {0}", manager.Busy ? "Working…" : state.ToString());
        Gui.SameLine();
        Gui.TextDisabled("{0} loaded / {1} installed", manager.Loaded.Count, manager.Packages.Count);
        if (manager.Status is { } status)
        {
            Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Text, manager.StatusIsError ? Error : Accent);
            Gui.TextWrapped("{0}", status);
            Gui.PopStyleColor();
        }
    }

    private void DrawMods()
    {
        DrawModActions();
        Gui.SeparatorText("Installed Mods");
        DrawModSearch();
        if (manager.Packages.Count == 0)
        {
            Gui.TextDisabled("No Mods installed");
            Gui.TextWrapped("Use Add Mod to import a package.");
            return;
        }
        var loaded = manager.Loaded.Where(mod => mod.AssemblyPath is not null)
            .ToDictionary(mod => mod.AssemblyPath!, StringComparer.Ordinal);
        float versionWidth = Gui.CalcTextSize("Version").x;
        foreach (var mod in loaded.Values)
            versionWidth = Math.Max(versionWidth, Gui.CalcTextSize(mod.Version).x);
        versionWidth = Math.Min(versionWidth + 4 * density, Gui.GetContentRegionAvail().x * 0.32f);
        if (Gui.BeginTable("Mods", 3,
                (int)(ImGuiTableFlags.ImGuiTableFlags_RowBg | ImGuiTableFlags.ImGuiTableFlags_BordersInnerH),
                default) != 0)
        {
            const int fixedWidth = (int)ImGuiTableColumnFlags.ImGuiTableColumnFlags_WidthFixed;
            Gui.TableSetupColumn("State", fixedWidth, 64 * density * manager.UiScale);
            Gui.TableSetupColumn("Mod", (int)ImGuiTableColumnFlags.ImGuiTableColumnFlags_WidthStretch);
            Gui.TableSetupColumn("Version", fixedWidth, versionWidth);
            Gui.TableHeadersRow();
            bool found = false;
            foreach (var package in manager.Packages)
            {
                loaded.TryGetValue(package.AssemblyPath, out var mod);
                if (!MatchesSearch(package, mod)) continue;
                found = true;
                DrawModRow(package, mod);
            }
            Gui.EndTable();
            if (!found) Gui.TextDisabled("No matching Mods");
        }
        if (manager.Packages.FirstOrDefault(package => package.AssemblyPath == _selectedEntry) is { } selected)
        {
            loaded.TryGetValue(selected.AssemblyPath, out var mod);
            Gui.SeparatorText("Mod Details");
            Gui.TextWrapped("{0}", DisplayName(selected, mod));
            if ((mod?.Id ?? selected.ExpectedId) is { } id) Gui.TextDisabled("{0}", id);
            if (mod is not null) Gui.TextWrapped("Version {0}", mod.Version);
            Gui.TextWrapped("{0}", manager.Key(selected));
        }
    }

    private unsafe void DrawModSearch()
    {
        Gui.SetNextItemWidth(-1);
        fixed (byte* buffer = _searchBuffer)
            if (Gui.InputTextWithHint("##mod-search", "Search Mods", (sbyte*)buffer, (nuint)_searchBuffer.Length) != 0)
                _search = Encoding.UTF8.GetString(_searchBuffer.AsSpan(0, Array.IndexOf(_searchBuffer, (byte)0))).Trim();
    }

    private bool MatchesSearch(ModCandidate package, ModSnapshot? mod) =>
        _search.Length == 0 ||
        DisplayName(package, mod).Contains(_search, StringComparison.OrdinalIgnoreCase) ||
        manager.Key(package).Contains(_search, StringComparison.OrdinalIgnoreCase) ||
        (mod?.Id ?? package.ExpectedId)?.Contains(_search, StringComparison.OrdinalIgnoreCase) == true;

    private void DrawModActions()
    {
        bool running = manager.State is HostState.Running or HostState.Faulted;
        var hostAction = running ? "Stop" : "Start";
        float width = Gui.GetContentRegionAvail().x;
        var hostSize = new ImVec2 { x = Math.Max(56 * density, Gui.CalcTextSize(hostAction).x + 24 * density), y = 44 * density };
        var scanSize = new ImVec2 { x = Gui.CalcTextSize("Scan").x + 24 * density, y = hostSize.y };
        var addSize = new ImVec2 { x = Gui.CalcTextSize("Add Mod").x + 24 * density, y = hostSize.y };

        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        if (Gui.Button(hostAction, hostSize) != 0)
        {
            if (running) manager.Stop();
            else manager.Start();
        }
        Gui.SameLine();
        if (Gui.Button("Scan", scanSize) != 0) manager.Rescan();
        if (width >= hostSize.x + scanSize.x + addSize.x + 16 * density) Gui.SameLine();
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Text, Color(0x191833));
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Button, Accent);
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_ButtonHovered, Color(0xC6C3FF));
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_ButtonActive, Color(0x9290E5));
        if (Gui.Button("Add Mod", addSize) != 0) manager.Import();
        Gui.PopStyleColor(4);
        Gui.EndDisabled();
    }

    private void DrawModRow(ModCandidate package, ModSnapshot? mod)
    {
        Gui.PushID(manager.Key(package));
        Gui.TableNextRow();
        Gui.TableSetColumnIndex(0);
        bool enabled = manager.IsEnabled(package);
        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        if (Gui.Checkbox("##enabled", ref enabled) != 0) manager.SetEnabled(package, enabled);
        Gui.EndDisabled();
        Gui.TextColored(mod is not null ? Accent : enabled ? Warning : Muted,
            mod is not null ? "Loaded" : enabled ? "Pending" : "Disabled");

        Gui.TableSetColumnIndex(1);
        byte selected = package.AssemblyPath == _selectedEntry ? (byte)1 : (byte)0;
        if (Gui.Selectable(DisplayName(package, mod) + "###entry", selected, 0,
                new ImVec2 { y = 44 * density }) != 0)
            _selectedEntry = selected == 0 ? package.AssemblyPath : null;
        if (mod is { HasSettings: true } && !manager.Busy &&
            Gui.Button("Settings", new ImVec2 { y = 44 * density }) != 0)
        {
            _settingsModId = mod.Id;
            _openSettings = true;
            manager.ClearStatus();
        }
        Gui.TableSetColumnIndex(2);
        Gui.AlignTextToFramePadding();
        Gui.TextWrapped("{0}", mod?.Version ?? "—");
        Gui.PopID();
    }

    private static string DisplayName(ModCandidate package, ModSnapshot? mod) =>
        mod?.Name ?? package.ExpectedId ?? Path.GetFileNameWithoutExtension(package.AssemblyPath);

    private void DrawModSettings()
    {
        const string popup = "Mod Settings";
        if (_openSettings)
        {
            Gui.OpenPopup(popup);
            _openSettings = false;
        }
        if (Gui.BeginPopupModal(popup, (int)ImGuiWindowFlags.ImGuiWindowFlags_AlwaysAutoResize) == 0)
            return;

        try
        {
            var mod = manager.Loaded.FirstOrDefault(mod => mod.Id == _settingsModId && mod.HasSettings);
            if (mod is null || manager.State != HostState.Running)
            {
                Gui.CloseCurrentPopup();
                return;
            }

            Gui.TextUnformatted(mod.Name);
            if (manager.Status is { } status)
            {
                Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Text, manager.StatusIsError ? Error : Accent);
                Gui.TextWrapped("{0}", status);
                Gui.PopStyleColor();
            }
            if (manager.Busy)
                Gui.TextDisabled("Saving…");
            else if (!manager.DrawModSettings(mod.Id))
            {
                Gui.CloseCurrentPopup();
                return;
            }

            Gui.Separator();
            var size = new ImVec2 { y = 44 * density };
            if (mod.CanSaveSettings)
            {
                Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
                if (Gui.Button("Save", size) != 0) manager.SaveModSettings(mod);
                Gui.EndDisabled();
                Gui.SameLine();
            }
            if (Gui.Button("Close", size) != 0) Gui.CloseCurrentPopup();
        }
        finally { Gui.EndPopup(); }
    }

    private void DrawConsole()
    {
        if (Gui.BeginTabBar("Console") == 0) return;
        if (Gui.BeginTabItem("Log") != 0)
        {
            DrawLog();
            Gui.EndTabItem();
        }
        if (Gui.BeginTabItem("Settings") != 0)
        {
            DrawSettings();
            Gui.EndTabItem();
        }
        Gui.EndTabBar();
    }

    private void DrawLog()
    {
        if (Gui.Button("Clear", new ImVec2 { y = 44 * density }) != 0) manager.ClearLog();
        var messages = manager.Messages;
        Gui.SameLine();
        Gui.AlignTextToFramePadding();
        Gui.TextDisabled("{0} entries", messages.Count);
        if (Gui.BeginChild("Messages", default, (int)ImGuiChildFlags.ImGuiChildFlags_Borders) != 0)
        {
            bool follow = Gui.GetScrollY() >= Gui.GetScrollMaxY() - 1;
            foreach (var entry in messages)
            {
                Gui.TextColored(entry.IsError ? Error : Muted, "{0:HH:mm:ss}  {1}", entry.Time,
                    entry.IsError ? "Error" : "Info");
                Gui.TextWrapped("{0}", entry.Message);
                Gui.Separator();
            }
            if (follow && messages.Count != 0) Gui.SetScrollHereY(1);
        }
        Gui.EndChild();
    }

    partial void DrawPlatformSettings();

    private void DrawSettings()
    {
        DrawPlatformSettings();
        Gui.SeparatorText("Storage");
        Gui.TextDisabled("Mod directory");
        Gui.TextWrapped("{0}", manager.DirectoryPath);
        Gui.SeparatorText("Interface");
        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        manager.UiScale = DrawSlider("UI scale", manager.UiScale, 0.85f, 1.5f, "%.2fx");
        manager.ScrollbarWidth = DrawSlider("Scrollbar width", manager.ScrollbarWidth, 12, 28, "%.0f dp");
        manager.GrabSize = DrawSlider("Slider handle size", manager.GrabSize, 16, 36, "%.0f dp");
        if (Gui.Button("Save settings", new ImVec2 { y = 44 * density }) != 0) manager.SaveSettings();
        Gui.EndDisabled();
    }

    private static float DrawSlider(string label, float value, float min, float max, string format)
    {
        Gui.TextUnformatted(label);
        Gui.SetNextItemWidth(-1);
        Gui.SliderFloat("##" + label, ref value, min, max, format);
        return value;
    }

    private static ImVec4 Color(uint rgb, float alpha = 1) => new()
    {
        x = ((rgb >> 16) & 255) / 255f,
        y = ((rgb >> 8) & 255) / 255f,
        z = (rgb & 255) / 255f,
        w = alpha
    };
}
