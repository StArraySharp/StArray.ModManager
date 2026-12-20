# 从 1.x 迁移到 2.0

[English](../en/MIGRATION.md)

先备份 Mod 和设置。在新目录中安装宿主与同一版本的管理器，重新编译 Mod，逐个验证加载和卸载。旧版更新器仍使用仓库根目录的 [version.json](../../version.json) 获取 1.0.6，不能用它部署 2.0。

| 迁移项 | 2.0 的做法 |
| --- | --- |
| 入口与生命周期 | 用程序集特性 `ModEntryPoint` 指定入口，或在 `mod.json` 中声明。需要服务和数据目录时实现 `IContextualModPlugin`，用 `context.Own` 登记资源。参见 [Hello Mod](../../samples/HelloMod/README.zh-CN.md)。 |
| 绘制 | `IModPlugin` 不再调用 `OnBackgroundGUI` 和 `OnForegroundGUI`。覆盖层由宿主在图形帧内绘制，字体及图标由宿主加载。参见[图形接入](GRAPHICS.md)。 |
| 设置 | 实现 `IModSettings.OnGui()` 提供设置页。实现 `IPersistentModSettings` 后由宿主读取和保存。优先读取数据目录中的 `settings.json`，文件不存在时才尝试 Mod 目录。 |
| Hook | 按[声明式 Hook](HOOKS.md) 迁移特性与源生成器。宿主提供 Hook 服务和覆盖全部调用方的[协调器](SEAM.md)。 |
| 日志 | 通过 `UseDiagnostics` 接收宿主诊断。文件写入及轮转由宿主负责。 |
| Android 更新 | [EGL 示例](../../samples/AndroidEglHook/README.zh-CN.md)支持独立管理器 DLL 的本地激活和加载失败回退。下载、验签和原子替换由更新器负责。 |

每个进程同时只能有一个活动的 `ModManagerHost`。停止后需构建新实例。若释放失败并仍持有资源，请对原实例重试 `StopAsync`。Unity 会话和全局 Seam 协调器也有进程级约束。

[Unity 测试](UNITY.md)未覆盖所有真实 Player 环境。[iOS 示例](../../samples/iOSApp/README.zh-CN.md)需单独构建、签名和启用 JIT，尚待真机验证。
