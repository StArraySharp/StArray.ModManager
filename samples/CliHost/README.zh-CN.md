# 命令行宿主

[English](README.md)

此 .NET 10 命令行示例在 Windows、Linux 和 macOS 上以无界面方式运行 ModManager，适合从指定目录加载 Mod。参见[构建要求](../../docs/zh/README.md#构建和验证)。

在仓库根目录启动宿主，按 Ctrl+C 停止。Windows 上使用 MSYS2 Bash 执行命令。

```bash
dotnet run --project samples/CliHost -c Release -- --base artifacts/cli-host
```

| 参数 | 用途 |
| --- | --- |
| `--base <dir>` | 设置宿主基目录。相对路径以工作目录为基准，默认使用应用程序所在目录。 |
| `--mods <dir>` | 设置 Mod 搜索目录，默认为基目录下的 `Mods`。 |
| `--data <dir>` | 设置 Mod 数据目录，默认为基目录下的 `ModData`。 |
| `--install <dir>` | 记录安装目标，默认使用 Mod 搜索目录。 |
| `--once` | 启动宿主，打印状态和已加载的 Mod，然后停止。 |
| `--help`、`-h` | 打印用法并退出。 |

`--mods`、`--data` 和 `--install` 的相对路径以 `--base` 为基准。使用上述命令时，把 Mod 及其依赖放入 `artifacts/cli-host/Mods/<ModName>/`。示例启动时会创建配置的目录。要运行自带 Mod 的示例，参见[无界面宿主](../HeadlessHost/README.zh-CN.md)。
