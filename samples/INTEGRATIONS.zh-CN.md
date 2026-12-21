# 接入示例

[English](INTEGRATIONS.md)

| 示例 | 用途 |
| --- | --- |
| [HeadlessHost](HeadlessHost/README.zh-CN.md) | 在 .NET 应用中嵌入 `ModManagerHost` 并加载示例 Mod。 |
| [HelloMod](HelloMod/README.zh-CN.md) | 声明 Mod 入口，并登记卸载时要释放的资源。 |
| [CrossPlatformMod](CrossPlatformMod/README.zh-CN.md) | 在桌面和 Android 共用 Mod 入口，调用平台 API，并按需加载 Mod 自带的 DEX。 |
| [CliHost](CliHost/README.zh-CN.md) | 在 Windows、Linux 或 macOS 上运行无界面命令行宿主。 |
| [CoreholdConfig](CoreholdConfig/README.zh-CN.md) | 配置 Windows x64 Corehold 入口和运行时路径。 |
| [LinuxPreload](LinuxPreload/README.zh-CN.md) | 通过 `LD_PRELOAD` 和 `hostfxr` 在 Linux 进程中启动无界面宿主。 |
| [ExistingImGui](ExistingImGui/README.zh-CN.md) | 在宿主已有的 ImGui 帧中绘制共享管理面板，自行指定 Mod 状态和布局目录。 |
| [AndroidApp](AndroidApp/README.zh-CN.md) | 在独立 Java Android 应用中使用预览版 CoreCLR AAR 启动和停止 ModManager。 |
| [AndroidEglHook](AndroidEglHook/README.zh-CN.md) | 在 Android 应用的 EGL 画面上通过 ImGui 窗口触控管理 Mod。 |
| [iOSApp](iOSApp/README.zh-CN.md) | 在 iOS ARM64 CoreCLR 宿主中通过 ImGui 和 Metal 面板触控管理 Mod，使用系统键盘搜索。 |

原生图形 Hook、Unity 运行时反射及 Android 宿主接入细节见平台指南。[图形接入](../docs/zh/GRAPHICS.md) · [Unity](../docs/zh/UNITY.md) · [Android](../docs/zh/ANDROID.md)
