using System.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using ImGui4NET;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.ImGui;

public partial class ModManagerPanel(IImGuiModManager manager, float density, int flags = 0)
{
    private static readonly ImVec4 Accent = Color(0xABA8FF);
    private static readonly ImVec4 Muted = Color(0x929AB5);
    private static readonly ImVec4 Success = Color(0x75D6A4);
    private static readonly ImVec4 Disabled = Color(0x8991A8);
    private static readonly ImVec4 Warning = Color(0xFFD285);
    private static readonly ImVec4 Error = Color(0xFF8585);
    private int _page;
    private float Unit => density * manager.UiScale;
    private static bool Touch => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
    private static ImVec2 Size(float x, float y) => new() { x = x, y = y };
    private string? _selectedEntry;
    private string? _settingsModId;
    private bool _openSettings;
    private readonly byte[] _searchBuffer = new byte[256];

    /// <summary>Optional host editor. Set and invoke on the panel's render thread.</summary>
    public Action<string>? RequestSearchEditor { get; set; }

    public void SetSearchText(string text)
    {
        Array.Clear(_searchBuffer);
        var end = text.IndexOf('\0');
        Encoding.UTF8.GetEncoder().Convert(end < 0 ? text.AsSpan() : text.AsSpan(0, end),
            _searchBuffer.AsSpan(0, _searchBuffer.Length - 1), true, out _, out var count, out _);
        _search = Encoding.UTF8.GetString(_searchBuffer, 0, count).Trim();
    }
    private string _search = "";
    private bool _chinese;

    // Font Awesome 7 Free Solid glyphs (U+F000 private use area).
    private const string IconSearch = "\uF002";
    private const string IconClose = "\uF00D";
    private const string IconGear = "\uF013";
    private const string IconRefresh = "\uF01E";
    private const string IconList = "\uF03A";
    private const string IconPlay = "\uF04B";
    private const string IconPlus = "\uF067";
    private const string IconSave = "\uF0C7";
    private const string IconTerminal = "\uF120";
    private const string IconSliders = "\uF1DE";
    private const string IconTrash = "\uF2ED";
    private static readonly ushort[] IconGlyphRanges =
        [0xF002, 0xF002, 0xF00D, 0xF00D, 0xF013, 0xF013, 0xF01E, 0xF01E, 0xF03A, 0xF03A, 0xF04B, 0xF04B,
         0xF067, 0xF067, 0xF0C7, 0xF0C7, 0xF120, 0xF120, 0xF1DE, 0xF1DE,
         0xF2ED, 0xF2ED, 0];
    private static byte[]? s_iconFontData;
    private static GCHandle s_iconFontPin;
    private static GCHandle s_iconRangePin;

    public unsafe void InitializeStyle()
    {
        _chinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
            CultureInfo.CurrentCulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        LoadSystemFont();
        var style = Gui.GetStyle();
        style->FontScaleDpi = density;
        style->WindowPadding = Size(16, 16);
        style->FramePadding = Size(10, 9);
        style->ItemSpacing = Size(8, 8);
        style->WindowRounding = 12;
        style->FrameRounding = style->TabRounding = 7;
        style->ChildRounding = style->GrabRounding = 6;
        style->WindowTitleAlign = Size(0, 0.5f);
        ImGuiStyle.ScaleAllSizes(style, density);
        style->Colors[(int)ImGuiCol.ImGuiCol_Text] = Color(0xEDF3F7);
        style->Colors[(int)ImGuiCol.ImGuiCol_TextDisabled] = Muted;
        style->Colors[(int)ImGuiCol.ImGuiCol_WindowBg] = Color(0x171A2C, 0.98f);
        style->Colors[(int)ImGuiCol.ImGuiCol_ChildBg] = Color(0x1D2136);
        style->Colors[(int)ImGuiCol.ImGuiCol_Border] = Color(0x303651);
        style->Colors[(int)ImGuiCol.ImGuiCol_TitleBg] = Color(0x1D2136);
        style->Colors[(int)ImGuiCol.ImGuiCol_TitleBgActive] = Color(0x222740);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBg] = Color(0x292F49);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBgHovered] = Color(0x353D5D);
        style->Colors[(int)ImGuiCol.ImGuiCol_FrameBgActive] = Color(0x464C79);
        style->Colors[(int)ImGuiCol.ImGuiCol_Button] = Color(0x292F49);
        style->Colors[(int)ImGuiCol.ImGuiCol_ButtonHovered] = Color(0x353D5D);
        style->Colors[(int)ImGuiCol.ImGuiCol_ButtonActive] = Color(0x535A8B);
        style->Colors[(int)ImGuiCol.ImGuiCol_CheckMark] = Accent;
        style->Colors[(int)ImGuiCol.ImGuiCol_SliderGrab] = Accent;
        style->Colors[(int)ImGuiCol.ImGuiCol_SliderGrabActive] = Color(0xC6C3FF);
        style->Colors[(int)ImGuiCol.ImGuiCol_Header] = Color(0x323A63);
        style->Colors[(int)ImGuiCol.ImGuiCol_HeaderHovered] = Color(0x424B7A);
        style->Colors[(int)ImGuiCol.ImGuiCol_HeaderActive] = Color(0x535A8B);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableHeaderBg] = Color(0x292F4D);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableRowBgAlt] = Color(0x20253B);
        style->Colors[(int)ImGuiCol.ImGuiCol_TableBorderLight] = Color(0x373D59);
        style->Colors[(int)ImGuiCol.ImGuiCol_Separator] = Color(0x303651);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrab] = Color(0x58638A);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrabHovered] = Color(0x737EAD);
        style->Colors[(int)ImGuiCol.ImGuiCol_ScrollbarGrabActive] = Accent;
    }

    public unsafe void Draw()
    {
        var style = Gui.GetStyle();
        style->FontScaleDpi = density * manager.FontScale;
        style->WindowPadding = Size(16 * Unit, 16 * Unit);
        style->ItemSpacing = Size(8 * Unit, 8 * Unit);
        style->FramePadding = Size(10 * Unit, 9 * Unit);
        style->ScrollbarSize = manager.ScrollbarWidth * density * manager.UiScale;
        style->GrabMinSize = manager.GrabSize * density * manager.UiScale;
        var display = Gui.GetIO()->DisplaySize;
        if ((flags & (int)ImGuiWindowFlags.ImGuiWindowFlags_NoResize) == 0)
        {
            var width = Math.Min(560 * density, display.x * .92f);
            var height = Math.Min(460 * density, display.y * .90f);
            Gui.SetNextWindowSize(Size(width, height), (int)ImGuiCond.ImGuiCond_FirstUseEver);
            var maximum = Touch ? Size(display.x, display.y) : Size(float.MaxValue, float.MaxValue);
            Gui.SetNextWindowSizeConstraints(Size(Math.Min(width, 320 * Unit), Math.Min(height, 260 * Unit)), maximum, null, null);
        }
        if (Gui.Begin(L("Mod Manager", "Mod 管理器"), flags) != 0)
        {
            var tabWidth = MathF.Floor((Gui.GetContentRegionAvail().x - 2 * style->ItemSpacing.x) / 3);
            DrawTab(0, IconList, L("Mod List", "Mod 列表"), tabWidth);
            Gui.SameLine();
            DrawTab(1, IconTerminal, L("Console", "控制台"), tabWidth);
            Gui.SameLine();
            DrawTab(2, IconSliders, L("Settings", "设置"), tabWidth);
            switch (_page)
            {
                case 0: DrawMods(); break;
                case 1: DrawConsole(); break;
                case 2: DrawSettings(); break;
            }
        }
        DrawModSettings();
        Gui.End();
    }

    private unsafe void DrawTab(int index, string icon, string label, float width)
    {
        var text = icon + "  " + label;
        var compact = Gui.CalcTextSize(text).x + 12 * Unit > width;
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Button, Color(0, 0));
        Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Text, _page == index ? Accent : Muted);
        Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_FramePadding, Size(0, 0));
        if (Gui.Button(compact ? icon : text, Size(width, Math.Max((Touch ? 46 : 38) * Unit, Gui.GetFontSize() + 8 * Unit))) != 0)
            _page = index;
        Gui.PopStyleVar();
        Gui.PopStyleColor(2);
        if (compact) Gui.SetItemTooltip(label);
        var min = Gui.GetItemRectMin();
        var max = Gui.GetItemRectMax();
        ImDrawList.AddLine(Gui.GetWindowDrawList(), Size(min.x, max.y - Unit), Size(max.x, max.y - Unit),
            Gui.GetColorU32(_page == index ? Accent : Color(0x303651)), _page == index ? 2 * Unit : Unit, 0);
    }

    private unsafe void DrawMods()
    {
        DrawToolbar();
        var packages = manager.Packages;
        var enabled = packages.Count(manager.IsEnabled);
        Gui.TextColored(Muted, L("Installed  {0}", "已安装  {0}"), packages.Count);
        var count = string.Format(L("Enabled  {0}", "已启用  {0}"), enabled);
        Gui.SameLine();
        Gui.SetCursorPosX(Gui.GetCursorPosX() + Math.Max(0, Gui.GetContentRegionAvail().x - Gui.CalcTextSize(count).x));
        Gui.TextColored(Muted, count);
        Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_WindowPadding, Size(12 * Unit, 0));
        var visible = Gui.BeginChild("Mods", default, (int)ImGuiChildFlags.ImGuiChildFlags_Borders) != 0;
        Gui.PopStyleVar();
        if (visible) DrawRows(packages);
        Gui.EndChild();
    }

    private void DrawRows(IReadOnlyList<ModCandidate> packages)
    {
        var index = new LoadedModIndex(manager.Loaded);
        var any = false;
        foreach (var package in packages)
        {
            var mod = index.Find(package.AssemblyPath);
            if (!MatchesSearch(package, mod)) continue;
            if (any)
            {
                Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_ItemSpacing, Size(0, 0));
                Gui.Separator();
                Gui.PopStyleVar();
            }
            DrawModRow(package, mod);
            any = true;
        }
        if (!any)
        {
            Gui.Spacing();
            Gui.TextDisabled(packages.Count == 0 ? L("No Mods installed", "尚未安装 Mod") : L("No matching Mods", "没有匹配的 Mod"));
        }
    }

    private unsafe void DrawToolbar()
    {
        var start = manager.State is HostState.Created or HostState.Stopped;
        var padding = Math.Max(6 * Unit, ((Touch ? 44 : 36) * Unit - Gui.GetFontSize()) / 2);
        Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_FramePadding, Size(10 * Unit, padding));
        var reserved = (start ? 3 : 2) * (Gui.GetFrameHeight() + Gui.GetStyle()->ItemSpacing.x);
        var inline = Gui.GetContentRegionAvail().x - reserved >= 80 * Unit;
        Gui.SetNextItemWidth(inline ? -reserved : -1);
        var externalEditor = RequestSearchEditor;
        fixed (byte* buffer = _searchBuffer)
            if (Gui.InputTextWithHint("##mod-search", IconSearch + "  " + L("Search Mods...", "搜索 Mod..."), (sbyte*)buffer, (nuint)_searchBuffer.Length,
                externalEditor is null ? 0 : (int)ImGuiInputTextFlags.ImGuiInputTextFlags_ReadOnly) != 0)
                _search = Encoding.UTF8.GetString(_searchBuffer.AsSpan(0, Array.IndexOf(_searchBuffer, (byte)0))).Trim();
        if (externalEditor is not null && Gui.IsItemClicked() != 0)
            externalEditor(Encoding.UTF8.GetString(_searchBuffer, 0, Array.IndexOf(_searchBuffer, (byte)0)));
        if (inline) Gui.SameLine();
        DrawModActions(start);
        Gui.PopStyleVar();
    }

    private bool MatchesSearch(ModCandidate package, ModSnapshot? mod) =>
        _search.Length == 0 || DisplayName(package, mod).Contains(_search, StringComparison.OrdinalIgnoreCase) ||
        manager.Key(package).Contains(_search, StringComparison.OrdinalIgnoreCase) ||
        (mod?.Id ?? package.ExpectedId)?.Contains(_search, StringComparison.OrdinalIgnoreCase) == true;

    private static bool IconButton(string icon, float side = 0)
    {
        if (side == 0) side = Gui.GetFrameHeight();
        Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_FramePadding, Size(0, 0));
        var clicked = Gui.Button(icon, Size(side, side)) != 0;
        Gui.PopStyleVar();
        return clicked;
    }

    private void DrawModActions(bool start)
    {
        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        if (start)
        {
            Gui.PushStyleColor((int)ImGuiCol.ImGuiCol_Text, Success);
            if (IconButton(IconPlay)) manager.Start();
            Gui.PopStyleColor();
            Gui.SetItemTooltip(L("Start", "启动"));
            Gui.SameLine();
        }
        if (IconButton(IconRefresh)) manager.Rescan();
        Gui.SetItemTooltip(L("Scan", "扫描"));
        Gui.SameLine();
        if (IconButton(IconPlus)) manager.Import();
        Gui.SetItemTooltip(L("Add Mod", "添加 Mod"));
        Gui.EndDisabled();
    }

    private unsafe void DrawModRow(ModCandidate package, ModSnapshot? mod)
    {
        var u = Unit;
        var origin = Gui.GetCursorScreenPos();
        var width = Gui.GetContentRegionAvail().x;
        var font = Gui.GetFontSize();
        var rowHeight = Math.Max((Touch ? 68 : 60) * u, 2 * font + 16 * u);
        var center = origin.y + rowHeight / 2;
        var check = Math.Max((Touch ? 36 : 24) * u, font + 4 * u);
        var gear = Math.Max((Touch ? 44 : 32) * u, font + 8 * u);
        var right = origin.x + width - gear;
        var left = origin.x + check + 10 * u;
        Gui.PushID(manager.Key(package));
        Gui.SetCursorScreenPos(Size(origin.x, center - check / 2));
        Gui.PushStyleVar((int)ImGuiStyleVar.ImGuiStyleVar_FramePadding, Size(0, (check - font) / 2));
        bool enabled = manager.IsEnabled(package);
        Gui.BeginDisabled(manager.Busy ? (byte)1 : (byte)0);
        if (Gui.Checkbox("##enabled", ref enabled) != 0) manager.SetEnabled(package, enabled);
        Gui.EndDisabled();
        Gui.PopStyleVar();
        var version = mod?.Version is { Length: > 0 } v ? (v.StartsWith('v') ? v : "v" + v) : "-";
        var versionWidth = Math.Min(Gui.CalcTextSize(version).x, Math.Max(0, (right - left) * .4f));
        var versionX = right - 12 * u - versionWidth;
        Gui.SetCursorScreenPos(Size(versionX, center - font / 2));
        Gui.TextColored(Muted, "{0}", FitText(version, versionWidth));
        if (Gui.IsItemHovered() != 0) Gui.SetItemTooltip("{0}", version);
        var nameWidth = Math.Max(1, versionX - left - 8 * u);
        byte selected = package.AssemblyPath == _selectedEntry ? (byte)1 : (byte)0;
        var displayName = DisplayName(package, mod);
        Gui.SetCursorScreenPos(Size(left, center - font - u));
        if (Gui.Selectable(FitText(displayName, nameWidth) + "###entry", selected, 0, Size(nameWidth, font)) != 0)
            _selectedEntry = selected == 0 ? package.AssemblyPath : null;
        if (Gui.IsItemHovered() != 0) Gui.SetItemTooltip("{0}", displayName);
        var color = mod is not null ? Success : enabled ? Warning : Disabled;
        var status = mod is not null ? L("Loaded", "已加载") : enabled ? L("Pending", "待加载") : L("Disabled", "已禁用");
        Gui.PushFont(null, Gui.GetStyle()->FontSizeBase * .84f);
        var y = center + 2 * u;
        ImDrawList.AddCircleFilled(Gui.GetWindowDrawList(), Size(left + 4 * u, y + Gui.GetFontSize() / 2), 3 * u, Gui.GetColorU32(color), 12);
        Gui.SetCursorScreenPos(Size(left + 13 * u, y));
        Gui.TextColored(color, FitText(status, right - left - 18 * u));
        Gui.PopFont();
        if (mod is { HasSettings: true })
        {
            Gui.SetCursorScreenPos(Size(right, center - gear / 2));
            if (IconButton(IconGear, gear))
            {
                _settingsModId = mod.Id;
                _openSettings = true;
                manager.ClearStatus();
            }
            Gui.SetItemTooltip(L("Settings", "设置"));
        }
        Gui.SetCursorScreenPos(origin);
        Gui.Dummy(Size(width, rowHeight - Gui.GetStyle()->ItemSpacing.y));
        Gui.PopID();
    }

    private static string FitText(string text, float width)
    {
        if (Gui.CalcTextSize(text).x <= width) return text;
        const string suffix = "...";
        var remaining = width - Gui.CalcTextSize(suffix).x;
        var length = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            remaining -= Gui.CalcTextSize(rune.ToString()).x;
            if (remaining < 0) break;
            length += rune.Utf16SequenceLength;
        }
        return text[..length] + suffix;
    }

    private static string DisplayName(ModCandidate package, ModSnapshot? mod) => mod?.Name ?? package.ExpectedId ?? Path.GetFileNameWithoutExtension(package.AssemblyPath);

    private void DrawModSettings()
    {
        const string popup = "Mod Settings";
        if (_openSettings) { Gui.OpenPopup(popup); _openSettings = false; }
        if (Gui.BeginPopupModal(popup, (int)ImGuiWindowFlags.ImGuiWindowFlags_AlwaysAutoResize) == 0) return;
        try
        {
            var mod = manager.Loaded.FirstOrDefault(item => item.Id == _settingsModId && item.HasSettings);
            if (mod is null || !manager.DrawModSettings(mod.Id)) { Gui.CloseCurrentPopup(); return; }
            if (IconButton(IconSave)) manager.SaveModSettings(mod);
            Gui.SetItemTooltip(L("Save", "保存"));
            Gui.SameLine();
            if (IconButton(IconClose)) Gui.CloseCurrentPopup();
            Gui.SetItemTooltip(L("Close", "关闭"));
        }
        finally { Gui.EndPopup(); }
    }

    private void DrawConsole()
    {
        if (IconButton(IconTrash)) manager.ClearLog();
        Gui.SetItemTooltip(L("Clear", "清空"));
        Gui.SameLine();
        Gui.TextDisabled(L("{0} entries", "{0} 条记录"), manager.Messages.Count);
        if (Gui.BeginChild("Messages", default, (int)ImGuiChildFlags.ImGuiChildFlags_Borders) != 0)
        {
            foreach (var entry in manager.Messages)
            {
                Gui.TextColored(entry.IsError ? Error : Muted, "{0:HH:mm:ss}  {1}", entry.Time, entry.IsError ? "Error" : "Info");
                Gui.TextWrapped("{0}", entry.Message);
                Gui.Separator();
            }
        }
        Gui.EndChild();
    }

    private void DrawSettings()
    {
        Gui.SeparatorText(L("Interface", "界面"));
        Gui.TextUnformatted(L("Control scale", "控件缩放"));
        Gui.SetNextItemWidth(-1);
        var controlScale = manager.UiScale;
        if (Gui.SliderFloat("##control-scale", ref controlScale, 0.75f, 1.5f, "%.2fx") != 0) manager.UiScale = controlScale;
        Gui.TextUnformatted(L("Font scale", "字体缩放"));
        Gui.SetNextItemWidth(-1);
        var fontScale = manager.FontScale;
        if (Gui.SliderFloat("##font-scale", ref fontScale, 0.75f, 1.5f, "%.2fx") != 0) manager.FontScale = fontScale;
        Gui.TextUnformatted(L("Scrollbar width", "滚动条宽度"));
        Gui.SetNextItemWidth(-1);
        var scrollbarWidth = manager.ScrollbarWidth;
        if (Gui.SliderFloat("##scrollbar-width", ref scrollbarWidth, 12, 28, "%.0f") != 0) manager.ScrollbarWidth = scrollbarWidth;
        Gui.TextUnformatted(L("Grab size", "滑块大小"));
        Gui.SetNextItemWidth(-1);
        var grabSize = manager.GrabSize;
        if (Gui.SliderFloat("##grab-size", ref grabSize, 16, 36, "%.0f") != 0) manager.GrabSize = grabSize;
        if (IconButton(IconSave)) manager.SaveSettings();
        Gui.SetItemTooltip(L("Save settings", "保存设置"));
    }

    private static ImVec4 Color(uint rgb, float alpha = 1) => new() { x = ((rgb >> 16) & 255) / 255f, y = ((rgb >> 8) & 255) / 255f, z = (rgb & 255) / 255f, w = alpha };

    private string L(string english, string chinese) => _chinese ? chinese : english;

    private static unsafe void LoadSystemFont()
    {
        var io = Gui.GetIO();
        bool chinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
            CultureInfo.CurrentCulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        bool loaded = false;
        if (chinese)
        {
            string[] paths = OperatingSystem.IsWindows()
                ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc"),
                   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "simsun.ttc")]
                : OperatingSystem.IsAndroid()
                    ? ["/system/fonts/NotoSansCJK-Regular.ttc", "/system/fonts/HarmonyOS_Sans_SC.ttf"]
                    : [];
            foreach (var path in paths)
            {
                if (!File.Exists(path)) continue;
                var font = ImFontAtlas.AddFontFromFileTTF(io->Fonts, path, 0, null, null);
                if (font != null) { io->FontDefault = font; loaded = true; break; }
            }
        }
        // The Metal sample already merged PingFang into its default font before starting CoreCLR.
        if (!loaded && io->FontDefault == null) io->FontDefault = ImFontAtlas.AddFontDefaultVector(io->Fonts, null);
        LoadIconFont(io->Fonts);
    }

    private static unsafe void LoadIconFont(ImFontAtlas* fonts)
    {
        try
        {
            if (s_iconFontData is null)
            {
                using var stream = typeof(ModManagerPanel).Assembly.GetManifestResourceStream(
                    "StArray.ModManager.ImGui.Fonts.fa-solid-900.ttf");
                if (stream is null) return;
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                s_iconFontData = copy.ToArray();
                s_iconFontPin = GCHandle.Alloc(s_iconFontData, GCHandleType.Pinned);
            }
            // A zero-initialized struct would clamp glyph advances and scale to zero.
            ImFontConfig config;
            ImFontConfig.ImFontConfig_Ctor(&config);
            config.FontDataOwnedByAtlas = 0; // The pinned resource is shared across contexts.
            config.MergeMode = 1;
            config.DstFont = Gui.GetIO()->FontDefault;
            config.PixelSnapH = 1;
            // ImGui keeps this glyph-range pointer until the atlas is built, so pin it
            // for the process lifetime instead of a temporary fixed scope.
            if (!s_iconRangePin.IsAllocated)
                s_iconRangePin = GCHandle.Alloc(IconGlyphRanges, GCHandleType.Pinned);
            ImFontAtlas.AddFontFromMemoryTTF(fonts,
                (void*)s_iconFontPin.AddrOfPinnedObject(), s_iconFontData.Length, 0, &config,
                (ushort*)s_iconRangePin.AddrOfPinnedObject());
        }
        catch { /* An unavailable icon font must not break the manager UI. */ }
    }
}
