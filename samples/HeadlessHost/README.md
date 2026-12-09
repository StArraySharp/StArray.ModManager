# Headless host

[简体中文](README.zh-CN.md)

This sample shows how to embed `ModManagerHost` in a .NET application. The build copies [HelloMod](../HelloMod/README.md) into `Mods/HelloMod` under the output directory, where the host discovers it. See the [build prerequisites](../../docs/en/README.md#build-and-verify).

From the repository root, run the sample once to load the mod, print its ID and version, and stop the host. On Windows, run the command in MSYS2 Bash.

```bash
dotnet run --project samples/HeadlessHost -c Release -- --once
```

Omit `-- --once` to keep the host running until you press Ctrl+C. The sample resolves `Mods` and `ModData` relative to the application output directory. HelloMod appends its load and unload messages to `hello.txt` in its own subdirectory under `ModData`.
