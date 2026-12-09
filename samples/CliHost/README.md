# CLI host

[简体中文](README.zh-CN.md)

This .NET 10 command-line sample hosts ModManager without a graphical frontend on Windows, Linux, and macOS. Use it to load mods from a directory you provide. See the [build prerequisites](../../docs/en/README.md#build-and-verify).

From the repository root, start the host and press Ctrl+C to stop it. On Windows, run the command in MSYS2 Bash.

```bash
dotnet run --project samples/CliHost -c Release -- --base artifacts/cli-host
```

| Option | Behavior |
| --- | --- |
| `--base <dir>` | Sets the host base directory. A relative value resolves from the working directory. The default is the application directory. |
| `--mods <dir>` | Sets the mod search directory. The default is `Mods` under the base directory. |
| `--data <dir>` | Sets the mod data directory. The default is `ModData` under the base directory. |
| `--install <dir>` | Records the install target. The default is the mod search directory. |
| `--once` | Starts the host, prints its state and loaded mods, then stops. |
| `--help`, `-h` | Prints usage and exits. |

Relative `--mods`, `--data`, and `--install` paths resolve from `--base`. With the example command, place a mod and its dependencies in `artifacts/cli-host/Mods/<ModName>/`. The sample creates the configured directories on startup. To run with an automatically bundled mod, see [Headless host](../HeadlessHost/README.md).
