# StArray.ModManager 文档

[English](../en/README.md)

## 构建和验证

需要 .NET SDK 11.0.100（可使用同一功能带的补丁版本）和 .NET 10 运行时。完整解决方案还需要 .NET 11 Android workload、Android SDK 和 JDK 17。[Seam 源码准备](SEAM.md) · [Android 环境](ANDROID.md)

从仓库根目录执行，Windows 上使用 MSYS2 Bash：

```bash
dotnet build StArray.ModManager.slnx -c Release
dotnet test tests/StArray.ModManager.Remake.Tests -c Release
dotnet run --project samples/HeadlessHost -c Release -- --once
```

测试项目和 `HeadlessHost` 可以单独运行，无需安装 Android workload。`HeadlessHost` 构建时复制 `HelloMod`，运行时加载它后退出。[示例索引](../../samples/INTEGRATIONS.zh-CN.md)

## 发布包

安装前面的构建依赖、Python 3、`zip` 和 `unzip`，在仓库根目录用 Bash 执行 `python tools/package_dlls.py 2.0.0`。脚本会构建 Release DLL 和 Android AAR，并生成 `artifacts/release/StArray.ModManager-2.0.0.zip`，根目录下包含 `core/`、`android/`、`linux/`、`windows/` 和 `analyzer/`，以及 `LICENSE` 和 `COPYING` 全文。

`android/StArray.ModManager.Android.net11-coreclr-arm64.aar` 可供 Java 和 Kotlin 应用通过 Gradle 接入。`android/ref/` 中的 `Mono.Android.dll` 和 `Java.Interop.dll` 是编译引用，运行时实现由宿主 App 提供。[Android 接入指南](ANDROID.md)

推送 `2.0.0` 或 `v2.0.0` 之类的版本标签，或手动运行 **Build release archive** 并填写版本。ZIP 可从运行记录的 **Artifacts** 下载。需要发布时，在创建 GitHub Release 时手动添加这个 ZIP。[构建工作流](../../.github/workflows/build-dlls.yml)

拉取请求和推送到主分支时，CI 在 Windows 与 Linux 上运行测试、构建 iOS 托管项目并运行无界面示例。标签和手动打包也必须先通过这两组检查。

## 接入指南

| 场景 | 指南 |
| --- | --- |
| 从 1.x 迁移，旧版更新器与兼容性 | [迁移指南](MIGRATION.md) |
| iOS ARM64、CoreCLR JIT 与 Metal（实验性，单独打包） | [iOS 示例](../../samples/iOSApp/README.zh-CN.md) |
| Windows Corehold 部署、参数及启停 | [Corehold](COREHOLD.md) |
| Windows、Linux 和 Android 图形接入与 ImGui | [图形接入](GRAPHICS.md) |
| Android 托管宿主、Java 桥接与 AAR | [Android](ANDROID.md) |
| Unity Mono / IL2CPP 反射和主线程调度 | [Unity 后端](UNITY.md) |
| 原生 Hook 生命周期和线程协调 | [Seam](SEAM.md) |
| 用特性和源生成器声明 Mod Hook | [声明式 Hook](HOOKS.md) |

## 许可证

本项目以 [GNU 宽通用公共许可证第 3 版（LGPL-3.0-only）](../../LICENSE) 授权，SPDX 标识为 `LGPL-3.0-only`。

LGPLv3 以 [GNU 通用公共许可证第 3 版（GPL-3.0-only）](../../COPYING) 的条款为基础，并附加 LGPLv3 的额外许可。分发本项目或其衍生作品时，请遵守相应条款，并随附 [LGPLv3](../../LICENSE) 与 [GPLv3](../../COPYING) 全文。第三方依赖仍适用其各自的许可证。
