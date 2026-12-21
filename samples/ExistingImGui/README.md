# Use ModManager in an existing ImGui frame

[简体中文](README.zh-CN.md)

Reference [ExistingImGui.csproj](ExistingImGui.csproj) and use matching ImGui4NET and native library versions. The sample embeds the Corehold panel, scans `mods`, loads mods, saves selections and reloads the host when a selection changes. The application owns the context, input, renderer and file picker.

```csharp
using StArray.ModManager.Samples.ExistingImGui;

// Attach once with the intended context current, before the first NewFrame.
await using var panel = new ModManagerImGuiPanel(appDirectory,
    Path.Combine(appDirectory, "state"), Path.Combine(appDirectory, "layout"));

// Call between NewFrame and Render each frame. The picker returns null on cancellation.
panel.Draw(PickModDll);
```

The second directory holds `disabled.json` and `interface.json`. The third holds `imgui.ini`. The style and layout file apply to the entire context. Use the panel on the render thread and end the `await using` scope after the last Render, before destroying the context. Use `panel.Manager` to inspect state or call `SetEnabled`. The picker accepts standalone Mod DLLs. Place packages with dependencies in `mods` and refresh.
