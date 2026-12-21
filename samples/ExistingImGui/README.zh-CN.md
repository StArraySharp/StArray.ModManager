# 在已有 ImGui 帧中接入 ModManager

[English](README.md)

引用 [ExistingImGui.csproj](ExistingImGui.csproj)，确保整个应用使用匹配的 ImGui4NET 和原生库。示例使用和 Corehold 一样的管理面板，负责扫描 `mods`、加载 Mod、保存开关并在切换后重载。应用负责创建上下文、输入、图形后端和文件选择器。

```csharp
using StArray.ModManager.Samples.ExistingImGui;

// 选中目标上下文后，在第一次 NewFrame 之前创建一次。
await using var panel = new ModManagerImGuiPanel(appDirectory,
    Path.Combine(appDirectory, "state"), Path.Combine(appDirectory, "layout"));

// 每帧在 NewFrame 和 Render 之间调用。取消选择时返回 null。
panel.Draw(PickModDll);
```

第二个目录保存 `disabled.json` 和 `interface.json`，第三个目录保存 `imgui.ini`。ImGui 的样式和布局文件作用于整个上下文。请在渲染线程上使用该实例，在最后一次 Render 后、销毁上下文前结束 `await using` 作用域。通过 `panel.Manager` 查询状态或调用 `SetEnabled`。导入支持带 Mod 入口的单个 DLL，带依赖的包请放到 `mods` 后刷新。
