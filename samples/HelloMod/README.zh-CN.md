# HelloMod

[English](README.md)

`HelloMod` 是 ID 为 `example.hello` 的托管 Mod。程序集级 `ModEntryPoint` 标记 `IContextualModPlugin` 实现。加载时，插件在自己的数据目录打开 `hello.txt`，并通过 `IModContext.Own` 登记写入器。卸载时，插件写入最后一行，随后由宿主释放写入器。[插件源码](HelloMod.cs)

## 运行示例

从仓库根目录运行无界面宿主。构建时会把 Mod 复制到宿主输出目录下的 `Mods/HelloMod`。[HeadlessHost](../HeadlessHost/README.zh-CN.md)

```bash
dotnet run --project samples/HeadlessHost -c Release -- --once
```

宿主输出 `Loaded example.hello 1.0.0` 后退出。`hello.txt` 位于 `samples/HeadlessHost/bin/Release/net10.0/ModData/` 下的 Mod 专属目录，目录名为 Mod ID 的 SHA-256 哈希。每次运行都会追加一行加载日志和一行卸载日志。
