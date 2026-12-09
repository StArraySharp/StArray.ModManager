# Windows Corehold configuration

[简体中文](README.zh-CN.md)

This config starts a headless ModManager Host through Corehold on Windows x64. Set up the .NET SDK and Seam before publishing. [Seam setup](../../docs/en/SEAM.md)

Publish the framework-dependent entry point from the repository root in MSYS2 Bash.

```bash
dotnet publish src/StArray.ModManager.Windows/Bootstrap/Corehold/StArray.ModManager.Windows.Corehold.csproj \
  -c Release -r win-x64 --self-contained false -o artifacts/corehold/managed
```

Install the Corehold bootstrap next to the application's executable, copy the complete publish output and the .NET 10 Windows x64 Runtime into the directories shown, and place each Mod and its dependencies in its own subdirectory under `mods/`. The sample config already sets `enabled` to `true`. [corehold.json](corehold.json)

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

Keep `--graphics none` for the first run and check `Corehold/logs/modmanager.log` for Host startup and Mod loading. WGL, DX11 and DX12 require the host to call `ConfigurePatching` with a coordinator that covers every native caller before `Entry`. [Corehold integration](../../docs/en/COREHOLD.md)
