# 无界面宿主

[English](README.md)

此示例演示如何在 .NET 应用中嵌入 `ModManagerHost`。构建时会将 [HelloMod](../HelloMod/README.zh-CN.md) 复制到输出目录下的 `Mods/HelloMod`，供宿主发现并加载。参见[构建要求](../../docs/zh/README.md#构建和验证)。

从仓库根目录运行一次，加载 Mod、打印其 ID 和版本，然后停止宿主。Windows 上使用 MSYS2 Bash 执行命令。

```bash
dotnet run --project samples/HeadlessHost -c Release -- --once
```

省略 `-- --once` 可让宿主持续运行，按 Ctrl+C 停止。`Mods` 和 `ModData` 相对于应用程序输出目录。HelloMod 将加载和卸载日志追加到 `ModData` 下自己的子目录中的 `hello.txt`。
