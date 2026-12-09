# 在已有 ImGui 帧中接入 ModManager

[English](README.md)

添加对 [ExistingImGui.csproj](ExistingImGui.csproj) 的项目引用，或将 [ModManagerImGuiPanel.cs](ModManagerImGuiPanel.cs) 复制到已引用 ModManager 和 ImGui4NET 的工程。整个应用应使用匹配版本的 ImGui4NET 和原生库。

在应用启动时创建并启动 `ModManagerHost`。

```csharp
using StArray.ModManager.Hosting;
using StArray.ModManager.Samples.ExistingImGui;

await using var host = ModManagerHost.CreateBuilder(appDirectory)
    .AddModDirectory(Path.Combine(appDirectory, "Mods"))
    .UseDiagnostics((message, error) => logger(message, error))
    .Build();
await host.StartAsync();
```

在渲染线程的 `NewFrame` 和 `Render` 之间调用 `Draw`，并将目标 ImGui 上下文设为当前上下文。

```csharp
ModManagerImGuiPanel.Draw(host);
```

面板显示 Host 状态和已加载的 Mod。ImGui 上下文、图形后端、输入和安装更新操作由应用管理。宿主须协调对当前上下文的访问，并在退出时先停止绘制，再调用 `await host.StopAsync()`。[图形接入](../../docs/zh/GRAPHICS.md)
