# Windows Corehold 配置

[English](README.md)

此配置通过 Corehold 在 Windows x64 上启动无界面的 ModManager Host。发布前先准备 .NET SDK 和 Seam。[Seam 设置](../../docs/zh/SEAM.md)

在仓库根目录使用 MSYS2 Bash 发布依赖共享运行时的托管入口。

```bash
dotnet publish src/StArray.ModManager.Windows/Bootstrap/Corehold/StArray.ModManager.Windows.Corehold.csproj \
  -c Release -r win-x64 --self-contained false -o artifacts/corehold/managed
```

将 Corehold 引导器放在应用可执行文件旁，按下列结构部署完整发布输出和 .NET 10 Windows x64 Runtime。每个 Mod 及其依赖放在 `mods/` 的独立子目录中。示例配置已将 `enabled` 设为 `true`。[corehold.json](corehold.json)

```text
App/
  App.exe
  winmm.dll
  Corehold/
    corehold.json
    runtime/
    managed/
    mods/
    data/
    logs/
```

首次运行保留 `--graphics none`，在 `Corehold/logs/modmanager.log` 中查看 Host 启动与 Mod 加载。启用 WGL、DX11 或 DX12 时，宿主须在 `Entry` 之前调用 `ConfigurePatching`，并提供覆盖所有原生调用线程的协调器。[Corehold 接入](../../docs/zh/COREHOLD.md)
