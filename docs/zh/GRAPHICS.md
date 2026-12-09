# 图形接入

基础 Host 可以无界面运行。平台 Hook 提供目标应用的渲染时机，可选的 `StArray.ModManager.ImGui` 提供绘制和输入适配。宿主也可以在自己的渲染循环中直接调用前端。

| 平台 | API | 接入入口 |
| --- | --- | --- |
| Windows | OpenGL | `WglGraphicsHook.Install()` |
| Windows | Direct3D 11 / 12 | `DirectXGraphicsHook.Install(DirectXHookApis)` |
| Linux | OpenGL / OpenGL ES | `LinuxGraphicsHooks.CreateGlx`（X11）或 `CreateEgl`（如 Wayland），然后调用 `Enable()` |
| Android | OpenGL ES | `AndroidGraphicsHooks.CreateEgl`，然后调用 `Enable()` |
| Linux / Android | Vulkan | 对应平台的 `CreateVulkan`，然后调用 `Enable()` |

## Windows

下面以 DX11 为例。`hostPatchCoordinator` 由宿主提供，`targetHwnd` 是宿主管理的窗口句柄，`DrawUi` 是宿主的绘制回调。

```csharp
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.ImGui;
using StArray.ModManager.Windows.Rendering;

var factory = new SeamNativeHookFactory(hostPatchCoordinator);
using var sink = new ImGuiFrameSink(new ImGuiFrontendOptions
{
    Draw = DrawUi,
    CreatePlatformBackend = _ => ImGuiPlatformBackends.Win32(targetHwnd)
});
using var hook = new DirectXGraphicsHook(factory, sink);
hook.Install(DirectXHookApis.Direct3D11);
```

- 在 `DllMain` 和 loader lock 之外安装 Hook，只选择目标需要的 DX11 或 DX12。对于已存在的 DX12 交换链，调用 `AttachSwapChain(swapChain, directQueue)`，或用 `BindCommandQueue` 补齐队列关联。`directQueue` 必须是该交换链实际使用的 DIRECT queue。
- DXGI 帧借用交换链指针。前端在 `ResizeBuffers` / `ResizeBuffers1` 前释放覆盖层的 backbuffer 引用，DX12 还会等待覆盖层自身的 GPU 工作。应用提交 DX12 帧前须将 backbuffer 切回 `PRESENT` 状态。下一有效帧按实际尺寸重建。前端释放失败会阻止本次 resize，宿主可在清理条件满足后重试。
- WGL 使用同一工厂创建 `WglGraphicsHook`，用 `WglGraphicsHook.GetProcAddress` 解析当前上下文的 GL 函数，并为 Win32 后端设置 `openGl: true`。通过扩展 API 或自定义路径切换上下文前，调用 `ReleaseCurrentContext()`。Corehold 启动和部署见 [Corehold](COREHOLD.md)。

## Linux 与 Android

GLX 处理 `glXSwapBuffers`。EGL 处理 `eglSwapBuffers` 和 KHR/EXT swap-with-damage，覆盖层绘制会更新整张 surface。GL/GLES 均使用 framebuffer 像素尺寸，跳过零尺寸帧。关闭或自行切换上下文前，在拥有该上下文的渲染线程保持它 current，调用 `ReleaseCurrentContext()`。Android 的 `Activity`、`Surface` 和 `ANativeWindow` 约定见 [Android](ANDROID.md)。

### Vulkan

- 在实例、设备和交换链创建之前安装 Hook，以便跟踪对象及 `vkGetInstanceProcAddr` / `vkGetDeviceProcAddr` 返回的入口。
- 向 `CreateVulkan` 传入 `VulkanImGuiOverlayRenderer` 或自定义 `IVulkanOverlayRenderer`。提交成功会消耗原 Present 等待项。此时正常返回成功及二进制完成信号量，由 Hook 将其交给 Present。仅在跳过提交且原等待项仍可用时返回 `false`。
- 内置前端要求 present queue 支持 graphics，交换链具有 `COLOR_ATTACHMENT` 用途、单层、至少两个 image、`MinImageCount >= 2` 且创建 flags 为零。CONCURRENT 模式须包含 present queue family。EXCLUSIVE 模式默认仅接受设备唯一的 graphics family 与 present family 相同。宿主能保证图像归属时才启用 `AssumeExclusiveImageOwnedByPresentQueue`。扩展 `pNext`、设备组及元数据不完整的路径直接透传 Present。
- 销毁交换链、停用 Hook 或主动释放前端前，宿主须按 Vulkan 规则同步应用对 device 和 queue 的访问。停止并发提交后，等设备空闲并释放覆盖层资源。主动释放失败时，趁资源仍有效时重试。原生交换链或设备销毁时若清理失败，Hook 会记录错误并停用覆盖层。

## ImGui 前端

- GL/GLES 和 DX11/DX12 使用 `ImGuiFrameSink`，每个 surface 有自己的 ImGui context。`Draw` 在已开始的帧内运行，只提交 UI。GL/GLES 需提供当前上下文的 `GetGlProcAddress`，并可用 `GlslVersion` 匹配目标版本。
- ImGui4NET 与官方平台、渲染后端须使用兼容的 C++ ABI。当前工程统一引用 `1.93.1`，部署时应核对目标 RID 的原生库。宿主其他代码访问同一个 ImGui 原生实例时，也要协调用到全局 current context 的操作。
- 输入由宿主接线。Win32 通过 `SendInput` 调用 `HandleWin32Message`，Android 使用真实 `ANativeWindow*` 初始化平台后端并转发有效的 `AInputEvent*`。Linux 可用 `SendInput` 转发宿主事件。Vulkan 对应入口为 `renderer.SendInput(device, swapchain, action)`。
- 已拥有 ImGui context 和帧的宿主可在现有帧中绘制面板，参见 [ExistingImGui 示例](../../samples/ExistingImGui/README.zh-CN.md)。

## Hook 生命周期

首次安装原生 Hook 时，`ISeamPatchCoordinator` 必须覆盖可能进入目标入口和跳板的线程。协作式协调器仅涵盖显式注册执行范围的线程。将图形适配器和原生委托类型保留在宿主或共享程序集；Seam 分发器和跳板会驻留到进程结束。停机时在原生回调之外停用 Hook，等待在途回调退出，再释放前端。GL/GLES 资源仍须在所属上下文中清理。详情见 [Seam](SEAM.md)。

## 构建与测试

从仓库根目录运行。Android 原生依赖和设备接入另见 [Android](ANDROID.md)。

```bash
dotnet build src/StArray.ModManager/ImGui/StArray.ModManager.ImGui.csproj
dotnet test tests/StArray.ModManager.Remake.Tests/StArray.ModManager.Remake.Tests.csproj \
  --filter "FullyQualifiedName~ImGuiFrameSinkTests|FullyQualifiedName~WindowsGraphicsTests|FullyQualifiedName~UnixGraphicsTests"
```
