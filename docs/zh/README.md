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

## 接入指南

| 场景 | 指南 |
| --- | --- |
| Windows Corehold 部署、参数及启停 | [Corehold](COREHOLD.md) |
| Windows、Linux 和 Android 图形接入与 ImGui | [图形接入](GRAPHICS.md) |
| Android 托管宿主、Java 桥接与 AAR | [Android](ANDROID.md) |
| Unity Mono / IL2CPP 反射和主线程调度 | [Unity 后端](UNITY.md) |
| 原生 Hook 生命周期和线程协调 | [Seam](SEAM.md) |
| 用特性和源生成器声明 Mod Hook | [声明式 Hook](HOOKS.md) |
