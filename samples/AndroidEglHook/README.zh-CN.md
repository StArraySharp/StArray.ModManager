# Android EGL Hook 示例

[English](README.md)

这个 .NET for Android 应用在 OpenGL ES 3 画面上叠加可操作的 Mod Manager。应用先绘制自己的画面，再调用应用内的 `eglSwapBuffers` 转发函数。Seam 回调通过 `ImGuiFrameSink` 绘制管理器，然后调用原函数呈现这一帧。

转发函数的调用方全由示例控制，使用 `SeamCooperativeCoordinator` 协调入口修改。转发函数调用系统 `libEGL.so` 的导出函数。若接入时要修改系统导出入口，协调器必须覆盖全部原生调用方。[图形接入](../../docs/zh/GRAPHICS.md)

## 真机运行

安装仓库要求的 .NET SDK、Android workload 和 JDK，以及支持 `-fpatchable-function-entry` 的 Android NDK。使用 API 26 或以上且支持 OpenGL ES 3 的 ARM64 安卓设备。将 `NDK_CLANG` 设为 NDK 中 `toolchains/llvm/prebuilt/<host>/bin/clang` 的路径，Windows 下使用 `clang.exe`。

当前固定版本的 ImGui4NET 原生库采用 4 KB 对齐，请在使用 4 KB 内存页的设备上运行示例。

在仓库根目录执行以下命令。

```bash
dotnet build src/StArray.ModManager.Android -c Release -r android-arm64
dotnet build samples/AndroidEglHook -c Release "-p:NdkClang=$NDK_CLANG"
adb -d install -r samples/AndroidEglHook/bin/Release/net11.0-android/com.starray.modmanager.eglhook-Signed.apk
adb -d shell am start -n com.starray.modmanager.eglhook/.MainActivity
adb -d logcat -d -s ModManagerEglSample
```

在 **Mod List** 页可启动或停止宿主、扫描已安装的 Mod，以及修改启用状态。表格显示每个 Mod 的加载状态和已加载的版本。点按名称可查看详情。点击 **Add Mod** 打开 Android 文件选择器，选择 Mod 入口 DLL，或包含入口 DLL、可选的 `mod.json` 和私有依赖的 ZIP。示例将文件导入应用私有的 `files/mods`，并保留已有的同名包。导入上限为 128 MB，ZIP 最多包含 4096 个条目。

示例会保存 Mod 启用状态，状态变更时会重启正在运行的宿主。**Console → Log** 显示带时间的宿主生命周期和错误日志。**Console → Settings** 显示 Mod 目录，可调整并保存界面缩放、滚动条宽度和滑块手柄尺寸。点标题栏左侧箭头可折叠或展开窗口，拖动标题栏可移动窗口。[管理面板](../../src/StArray.ModManager.Android.Manager/ModManagerPanel.cs) · [EGL 绘制与 Hook](EglFrame.cs) · [Android 环境配置](../../docs/zh/ANDROID.md)

## 管理器模块

APK 提供 EGL、触控转发、Android 服务和 V1 入口契约。独立的 `StArray.ModManager.Android.Manager.dll` 提供管理窗口、Mod 导入、设置和宿主控制。运行 `dotnet build src/StArray.ModManager.Android.Manager -c Release` 生成模块。更新器校验发布包后，可将 DLL 原子写入应用私有目录的 `files/manager-update/StArray.ModManager.Android.Manager.dll`。重启 App 进程后使用新模块。DLL 加载失败或工厂无法创建时，示例会回退到 APK 内置版。托管和原生依赖由 APK 提供。示例提供本地激活，下载和验签由更新器负责。[模块选择代码](ManagerModule.cs)

## Mod 专属设置

已加载的 Mod 实现 `IModSettings` 后，**Mod List** 对应条目会出现 **Settings** 按钮。`OnGui()` 使用示例共享的 ImGui4NET 程序集在设置窗口内绘制控件。实现 `IPersistentModSettings` 可提供读写逻辑并显示 **Save** 按钮。宿主把设置写到该 Mod 私有数据目录的 `settings.json`，并在 `OnLoad` 前读取。首次运行可从 Mod 包内同名文件读取默认值。[设置接口](../../src/StArray.ModManager/Runtime/IModSettings.cs)

## 触控接入

在 **Mod List** 点按 **Search Mods**，即可用 Android 软键盘搜索。宿主沿用 ImGui4NET Android 模板的 `SurfaceView` 和 `InputConnection` 设计。输入法保管候选文字，将确认后的 Unicode 文本以及退格、删除和回车交给当前 ImGui 上下文。Mod 设置里的 `InputText` 等控件也使用这条输入链路。软键盘改变画面尺寸时会保留 EGL 会话。设备提供对应的系统 CJK 字体时，示例会用它显示中文。[输入法接入代码](ImGuiSurfaceView.cs)

`SurfaceView` 接收 Android 的 `MotionEvent`，并按指针 ID 跟踪一根手指。示例把 View 坐标换算成 framebuffer 像素，再通过 `ImGuiFrameSink.SendInput` 送入触控位置和主键事件。抬手或系统取消手势时都释放主键。Surface 有效期间，`Choreographer` 使用同一个 ImGui 上下文逐帧重绘。Surface 销毁前停止绘制并释放 Hook 和 ImGui 资源，最后销毁 EGL。

示例由整个 Surface 接收触控。接入已有手势的应用时，在按下阶段决定由浮层还是应用接收这根手指，直到抬手或取消都交给同一方。触屏没有先前的悬停坐标时，可用浮层当前可见区域做命中判断。[Android 触控及 Surface 生命周期](MainActivity.cs)
