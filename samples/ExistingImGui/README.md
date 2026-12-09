# Use ModManager in an existing ImGui frame

[简体中文](README.zh-CN.md)

Add a project reference to [ExistingImGui.csproj](ExistingImGui.csproj), or copy [ModManagerImGuiPanel.cs](ModManagerImGuiPanel.cs) into a project that references ModManager and ImGui4NET. Use matching versions of ImGui4NET and its native libraries throughout the application.

Start a `ModManagerHost` during application startup.

```csharp
using StArray.ModManager.Hosting;
using StArray.ModManager.Samples.ExistingImGui;

await using var host = ModManagerHost.CreateBuilder(appDirectory)
    .AddModDirectory(Path.Combine(appDirectory, "Mods"))
    .UseDiagnostics((message, error) => logger(message, error))
    .Build();
await host.StartAsync();
```

Call `Draw` on the render thread between the host's `NewFrame` and `Render` calls with the intended ImGui context current.

```csharp
ModManagerImGuiPanel.Draw(host);
```

The panel displays the host state and loaded mods. The application owns the ImGui context, graphics backend, input, and any install or update controls. Coordinate access to the current context and stop drawing before calling `await host.StopAsync()` at shutdown. [Graphics integration](../../docs/en/GRAPHICS.md)
