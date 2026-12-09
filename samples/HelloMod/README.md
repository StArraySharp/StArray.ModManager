# HelloMod

[简体中文](README.zh-CN.md)

`HelloMod` is a managed mod with ID `example.hello`. The assembly-level `ModEntryPoint` marks the `IContextualModPlugin` implementation. At load time, the plugin opens `hello.txt` in its data directory and registers the writer with `IModContext.Own`. It writes a final line on unload, then the host disposes the writer. [Plugin source](HelloMod.cs)

## Run the example

From the repository root, run the headless host. Its build copies the mod into `Mods/HelloMod` under the host output directory. [HeadlessHost](../HeadlessHost/README.md)

```bash
dotnet run --project samples/HeadlessHost -c Release -- --once
```

The host prints `Loaded example.hello 1.0.0` and exits. Look for `hello.txt` in the mod's subdirectory under `samples/HeadlessHost/bin/Release/net10.0/ModData/`. The host names the subdirectory using the SHA-256 hash of the mod ID. The file appends one line on load and one on unload.
