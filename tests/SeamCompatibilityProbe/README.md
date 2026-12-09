# Seam compatibility probe

准备 Seam 源码后，从仓库根目录运行。[Seam 源码准备](../../docs/zh/SEAM.md)

```bash
dotnet run --project tests/SeamCompatibilityProbe -c Release
```

适用于 Windows / Linux x64。通过 ProjectReference 使用固定在 `external/Seam` 的源码，不依赖本机兄弟目录检出或同版本号的 NuGet 包。

程序实际安装 Hook 的范围是其自行分配的原生函数：覆盖短函数、长序言、直接/间接跳板、指针 ABI、Prepare 发布原函数、软启停、Dispose 后重启、Quiesce、Release 和两个已登记线程的并发路由切换。首次安装前没有这些工作线程，释放前先停止并等待全部工作线程。

程序对本机 GL/EGL/Vulkan 导出和 Windows DX11/DX12 vtable 入口只执行 **Prepare / Release**，确认真实代码能被解析、重定位、准备且入口字节不变，**不会 Enable，也不会通过 trampoline 调用系统图形函数**。这不等同于完整图形 Hook、resize、渲染或未登记驱动线程的在线安装验收。

Linux 需要 `libGL.so.1`、`libEGL.so.1` 和 `libvulkan.so.1`；Windows 需要 Vulkan loader 以及可创建设备的 DirectX 环境。缺失依赖会使程序失败，不静默跳过。
