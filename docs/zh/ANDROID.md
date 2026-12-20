# Android 接入

Android 库面向 API 26 及以上的 ARM64 应用，目标为 `net11.0-android`，使用 CoreCLR（`UseMonoRuntime=false`）。.NET for Android 宿主可直接引用平台项目，Java 和 Kotlin 应用可使用预览版 CoreCLR AAR。使用前请在 ARM64 Android 设备上验证运行时启动及桥接调用。

## 构建与组包

安装仓库 `global.json` 指定的 .NET SDK 11.0.100、匹配的 Android workload 和 JDK 17。当前 workload 用 Android SDK API 37 构建 AAR，引用 AAR 的 Gradle 示例使用 API 36。[Seam 设置](SEAM.md)

在仓库根目录执行以下命令。Windows 使用 MSYS2 Bash。

```bash
dotnet build src/StArray.ModManager.Android/StArray.ModManager.Android.csproj -c Release -r android-arm64
"$BASH" tools/package_android_coreclr_aar.sh
```

类库构建可传 `-p:AndroidSdkDirectory`、`-p:JavaSdkDirectory` 指定工具目录。组包脚本读取 `ANDROID_SDK_DIRECTORY` 和 `JAVA_SDK_DIRECTORY`，并使用 `jar`、`zip` 和 `unzip`。[组包脚本](../../tools/package_android_coreclr_aar.sh)

类库输出位于 `src/StArray.ModManager.Android/bin/Release/net11.0-android/android-arm64/`，包含托管程序集及仅含 Manifest 的基础 AAR。.NET for Android 宿主优先使用 `ProjectReference`，使用编译产物时需一并部署托管依赖并将基础 AAR 保留在 Android 平台 DLL 旁。组包脚本另行发布引导应用，生成 `artifacts/android/StArray.ModManager.Android.net11-coreclr-arm64.aar`。预览包由 `classes.jar` 中的 Java bridge 和 Java.Interop 类、`assets/starray-modmanager/managed/` 中的托管文件，以及 `jni/arm64-v8a/` 中的运行时库组成。Mono 变体需匹配各自的 runtime pack 和 bootstrap，当前预览构建仅提供 CoreCLR。

## .NET for Android 宿主

```csharp
using StArray.ModManager.Android.Hosting;

await using var host = AndroidHostServices.CreateBuilder(context).Build();
await host.StartAsync();
// Run the application.
await host.StopAsync();
```

默认使用 ADOFAI 共享目录 `ADOFAI/ModManager/mods` 作为 Mod 目录，`FilesDir/mod-data` 仍用于 Mod 私有数据。创建 `ADOFAI/enable_mod_manager` 后才会启动管理器。标记文件为空时只启用已有 Mod，若文件内容是 HTTP(S) 地址，启动时会下载 ZIP 或 DLL 并安装到该目录。应用可用 `modDirectory` 指定其他普通文件系统路径，或用 `.AddModDirectory(...)` 添加目录。通过 SAF 取得的 `content://` 应复制到应用控制的目录，或者交给自定义 Mod source。宿主服务可通过 `applicationServices` 传入，优先于惰性创建的 Seam `INativeHookFactory`。集成 Unity 时，传入 Unity 会话作为应用服务并显式共享后端程序集。[Unity 后端](UNITY.md)

## Mod 使用 Android API 和可选 DEX

Android Mod 可面向 `net11.0-android` 编译，直接调用 `Android.App`、`Android.Content` 等 API。宿主共享 `Mono.Android`、`Java.Interop` 和 ModManager 的 Android 程序集。发布时携带入口 DLL 和自己的私有依赖即可。

需要额外 Java 类时，可以用 D8 生成一个原始 `classes.dex`，与入口 DLL 放在同一目录。把宿主提供的 Java 接口作为编译依赖，使用自己的包名，并在需要时加载。普通 Mod 的加载流程不会扫描或加载 DEX。

```csharp
using StArray.ModManager.Android.Interop;

// context 是 IContextualModPlugin.OnLoad 收到的 IModContext。
var dex = File.ReadAllBytes(Path.Combine(context.ModDirectory, "classes.dex"));
var loader = context.Own(AndroidModDex.Load(dex));
using var entry = loader.LoadClass("com.example.mymod.Entry");
```

每次调用创建独立的 `InMemoryDexClassLoader`，默认以应用类加载器为父加载器。父加载器中的同名类优先。Mod 应在 `OnUnload` 中注销 Java 回调并释放持有的对象，让类加载器有机会被回收。该 API 负责加载普通 Java 类，.NET for Android 生成的 Java 回调包装仍需通过宿主构建注册。[AndroidModDex](../../src/StArray.ModManager.Android/Interop/AndroidModDex.cs)

## Java 和 Kotlin 应用接入

独立 Java 示例演示 Activity 如何在工作线程启动和停止无界面 ModManager 宿主。将生成的 AAR 复制到 `samples/AndroidApp/app/libs/StArray.ModManager.Android.net11-coreclr-arm64.aar`，按示例说明使用 Gradle 构建。[Android 应用示例](../../samples/AndroidApp/README.zh-CN.md)

自行接入时，将同一 AAR 放入 `app/libs/`，并在应用模块的 `build.gradle` 中声明依赖、最低 API 和 ARM64 ABI。

```groovy
android {
    defaultConfig {
        minSdk 26
        ndk { abiFilters 'arm64-v8a' }
    }
    packaging {
        jniLibs { useLegacyPackaging = true }
    }
}
dependencies {
    implementation files('libs/StArray.ModManager.Android.net11-coreclr-arm64.aar')
}
```

AAR 的 Manifest 声明了 `mono.MonoRuntimeProvider`。交由 Gradle 合并到应用 Manifest，由该 provider 初始化 CoreCLR。在进程级组件中持有一个 `com.starray.modmanager.AndroidModManager` 实例，在工作线程串行调用 `start(applicationContext, modDirectory)`、`getState()` 和 `stop()`。第二个参数传 `null` 时使用 `files/mods`。在设备上检查 logcat 中的 provider 初始化及托管程序集加载，确认启动返回 `Running`、停止返回 `Stopped`。

将 Mod 的私有托管依赖放在入口 DLL 同一目录。Android CoreCLR 从 APK 程序集存储启动，Mod 加载器从当前 Mod 的目录解析其私有依赖。启动和停止时的托管错误由 Java 桥接以 `Error: …` 返回，异常记录在 `StArray.ModManager` 日志中。

## Activity、Surface 与图形

Android EGL 示例通过应用内的 Swap 转发函数，在 OpenGL ES 画面上绘制 Mod Manager 窗口。[Android EGL Hook 示例](../../samples/AndroidEglHook/README.zh-CN.md)

```csharp
using StArray.ModManager.Android.Interop;

// On the UI thread, after the Activity has been created.
var lifecycle = new AndroidLifecycleBridge(activity, OnActivity, OnSurface, ReportError);
lifecycle.ObserveSurface(existingSurfaceView.Holder);
// OnDestroy, after the renderer retires the surface.
lifecycle.Dispose();
```

桥观察现有 Activity 与 Surface，Activity 重建后应重新创建桥。`OnActivity` 收到 `null` 表示暂停或分离，`AndroidSurfaceState.NativeWindow` 为零表示 Surface 已分离。有效值是借用的 `ANativeWindow*`，可用到下一次 Surface 通知或桥释放。渲染线程需要跨通知持有时，应在回调中 `AndroidNativeWindow.Acquire(state.NativeWindow)` 并在清理后释放该引用。GPU 清理须由拥有上下文的渲染线程完成，持有 native window 引用无法延长 EGL context 的生命周期。Surface 清理失败时桥保留窗口引用，调用方可保留桥并重试 `ObserveSurface` 或 `Dispose`。Host 的停止由应用显式管理。

显式使用 `AndroidGraphicsHooks.CreateEgl` 或 `CreateVulkan` 安装图形 Hook。EGL 使用 `libEGL.so`，Vulkan 使用 `libvulkan.so`，Vulkan 需在实例和设备创建前安装才可完整观察元数据。应用自行接入触摸/IME，可将 `ANativeWindow*` 交给 ImGui4NET Android backend。Seam 作为托管依赖随应用部署，首次修改目标入口前须提供覆盖所有原生调用线程的 `ISeamPatchCoordinator`。Hook 分发需要 JIT 与动态代码，退出前应停用并排空业务回调。NativeAOT、全量裁剪及设备图形行为仍待验证。[图形接入](GRAPHICS.md) · [Seam](SEAM.md)
