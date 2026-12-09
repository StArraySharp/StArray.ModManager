# Graphics integration

The base Host can run headless. Platform hooks supply render timing from the target application, and the optional `StArray.ModManager.ImGui` component handles drawing and input integration. A host can also call the frontend from its own render loop.

| Platform | API | Entry point |
| --- | --- | --- |
| Windows | OpenGL | `WglGraphicsHook.Install()` |
| Windows | Direct3D 11 / 12 | `DirectXGraphicsHook.Install(DirectXHookApis)` |
| Linux | OpenGL / OpenGL ES | `LinuxGraphicsHooks.CreateGlx` (X11) or `CreateEgl` (for example, Wayland), followed by `Enable()` |
| Android | OpenGL ES | `AndroidGraphicsHooks.CreateEgl`, followed by `Enable()` |
| Linux / Android | Vulkan | The platform factory's `CreateVulkan`, followed by `Enable()` |

## Windows

This example uses DX11. The host supplies `hostPatchCoordinator`, the window handle `targetHwnd`, and the `DrawUi` callback.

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

- Install hooks outside `DllMain` and the loader lock. Select the DX11 or DX12 APIs the target requires. For an existing DX12 swap chain, call `AttachSwapChain(swapChain, directQueue)` or provide its queue association with `BindCommandQueue`. Use the DIRECT queue associated with that swap chain.
- DXGI frames borrow the swap chain pointer. The frontend releases overlay backbuffer references before `ResizeBuffers` / `ResizeBuffers1`. DX12 also waits for the overlay's own GPU work. The application must return the DX12 backbuffer to `PRESENT` state before presenting. The next valid frame rebuilds resources using the actual dimensions. If frontend cleanup fails, the resize is blocked and the host can retry after resolving the failure.
- For WGL, create `WglGraphicsHook` with the same factory, use `WglGraphicsHook.GetProcAddress` to resolve GL functions for the current context, and set `openGl: true` on the Win32 backend. Call `ReleaseCurrentContext()` before switching away through an extension or a custom path. See [Corehold](COREHOLD.md) for deployment and launch configuration.

## Linux and Android

GLX handles `glXSwapBuffers`. EGL handles `eglSwapBuffers` and KHR/EXT swap-with-damage, updating the entire surface when the overlay draws. GL/GLES use framebuffer dimensions in pixels and skip zero-sized frames. Before shutdown or a custom context switch, call `ReleaseCurrentContext()` on the owning render thread while its context is current. See [Android](ANDROID.md) for `Activity`, `Surface`, and `ANativeWindow` ownership.

### Vulkan

- Install the hook before creating the instance, device, and swap chain so it can track those objects and the entry points returned by `vkGetInstanceProcAddr` and `vkGetDeviceProcAddr`.
- Pass `VulkanImGuiOverlayRenderer` or a custom `IVulkanOverlayRenderer` to `CreateVulkan`. Successful submission consumes the original Present waits. Return success and a binary completion semaphore without throwing, so the hook can pass it to Present. Return `false` only when the renderer skips submission and leaves the original waits available.
- The built-in renderer requires a graphics-capable present queue, `COLOR_ATTACHMENT` usage, one image layer, at least two images, `MinImageCount >= 2`, and zero swap-chain creation flags. CONCURRENT sharing must include the present queue family. EXCLUSIVE sharing defaults to a device whose only graphics family matches the present family. Set `AssumeExclusiveImageOwnedByPresentQueue` only when the host guarantees image ownership. The hook passes through Present for extension `pNext` chains, device groups, and objects with incomplete metadata.
- Follow Vulkan's external synchronization rules for device and queue access before destroying a swap chain, stopping the hook, or explicitly releasing the frontend. Stop concurrent submissions, wait for the device to become idle, and release overlay resources. Retry failed explicit cleanup while the resources are still valid. If cleanup fails during native swap-chain or device destruction, the hook logs the error and disables the overlay.

## ImGui frontend

- GL/GLES and DX11/DX12 use `ImGuiFrameSink`, which owns an ImGui context per surface. `Draw` runs inside an active frame and submits UI. For GL/GLES, provide `GetGlProcAddress` for the current context and set `GlslVersion` if the renderer needs a different shader version.
- Use compatible C++ ABIs for ImGui4NET and its platform and renderer backends. The project pins them to `1.93.1`. Check that the native libraries match the target RID. Coordinate other host calls to the same native ImGui instance that use the global current context.
- Route input through the host. On Win32, call `HandleWin32Message` through `SendInput`. On Android, initialize the backend with a real `ANativeWindow*` and forward a valid `AInputEvent*`. Linux hosts can forward events through `SendInput`. For Vulkan, use `renderer.SendInput(device, swapchain, action)`.
- Hosts that already own an ImGui context and frame can draw a panel inside it. See the [ExistingImGui example](../../samples/ExistingImGui/README.md).

## Hook lifecycle

When installing a native hook for the first time, `ISeamPatchCoordinator` must cover threads that can enter the target and its trampoline. The cooperative coordinator covers threads that explicitly register their execution scopes. Keep graphics adapters and native delegate types in host or shared assemblies, since the Seam dispatcher and trampoline live for the duration of the process. At shutdown, stop hooks outside native callbacks and wait for in-flight callbacks before releasing the frontend. Release GL/GLES resources in their owning contexts. See [Seam](SEAM.md) for details.

## Build and test

Run from the repository root. See [Android](ANDROID.md) for Android native dependencies and device setup.

```bash
dotnet build src/StArray.ModManager/ImGui/StArray.ModManager.ImGui.csproj
dotnet test tests/StArray.ModManager.Remake.Tests/StArray.ModManager.Remake.Tests.csproj \
  --filter "FullyQualifiedName~ImGuiFrameSinkTests|FullyQualifiedName~WindowsGraphicsTests|FullyQualifiedName~UnixGraphicsTests"
```
