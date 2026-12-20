# Seam 原生 Hook

Windows、Linux、Android、iOS 示例和 Corehold 通过 `ProjectReference` 使用 [Seam](https://github.com/StArraySharp/Seam) 源码。构建需要仓库根目录 `global.json` 指定的 .NET SDK，源码应位于 `external/Seam`。

## 准备源码

在仓库根目录初始化固定版本的 Seam 子模块。

```bash
git submodule update --init --recursive
```

## 安装与释放

| 操作 | 行为 |
| --- | --- |
| `PrepareUnManaged` / `PrepareManaged` | 准备 relay 和 trampoline，并提供原函数地址或委托。目标入口字节保持原样。 |
| `Enable` / `Disable` | 首次启用改写入口。后续启停原子切换路由。 |
| `Dispose` | 停用路由，保留 trampoline 和重新启用的能力。 |
| `Quiesce` | 停用路由并取得排他的执行范围。先结束该范围再调用 `Release`。 |
| `Release` | 恢复原入口字节并释放资源。 |

首次 `Enable`、`Quiesce` 和 `Release` 需要 `ISeamPatchCoordinator`。在合作宿主中，用同一个 `SeamCooperativeCoordinator` 的 `EnterExecution()` 包围每条可能执行目标入口、relay 或 trampoline 的路径。运行中的应用如果还有未登记的原生调用线程，需要由宿主提供覆盖这些线程的协调机制。仅排空已进入 ModManager dispatcher 的调用无法保证入口改写时的线程排除。

使用 ModManager 的 Hook 工厂时，进程级 dispatcher 持有传给 Seam 的委托。为支持 Mod 重载，将原生委托类型及其 ABI 参数类型放在宿主或显式共享的契约程序集中。见 [Corehold 接入](COREHOLD.md)和[图形接入](GRAPHICS.md)。

## 验证

在仓库根目录运行 ModManager 兼容性探针。探针在 Windows 和 Linux x64 上安装自有函数的 Hook，并对系统图形入口验证准备和释放。Windows 需要 Vulkan loader 和能创建设备的 DirectX 环境。Linux 需要 `libGL.so.1`、`libEGL.so.1` 和 `libvulkan.so.1`。系统图形入口的实际安装需在宿主中验证。

```bash
dotnet run --project tests/SeamCompatibilityProbe -c Release
```

上游回归测试使用 `external/Seam/global.json` 指定的 SDK。从该目录运行 `dotnet test tests/Seam.Tests/Seam.Tests.csproj -c Release`。Android 上游测试的范围见 [Seam Android 示例说明](../../external/Seam/samples/Seam.Sample.Android/README.md)，ModManager 的设备验证要求见 [Android 接入](ANDROID.md)。
