# Android Gradle 示例

[English](README.md)

此独立 Java 应用通过 CoreCLR 预览 AAR 启动和停止无界面的 ModManager Host。Activity 显示 Host 状态。Activity 重建时应用继续使用同一个桥接实例，并在后台线程串行执行操作。

## 构建与运行

安装 JDK 17 和 Android SDK API 36。示例的编译和目标 API 均为 36，使用 Gradle 8.13 Wrapper 和 Android Gradle Plugin 8.10.0。通过 `ANDROID_HOME` 或示例 `local.properties` 中的 `sdk.dir` 指定 SDK 路径。生成 AAR 还需要安装仓库要求的 .NET SDK 和 Android workload。[Android 构建要求](../../docs/zh/ANDROID.md)

从仓库根目录执行以下命令。Windows 上使用 MSYS2 Bash。

```bash
"$BASH" tools/package_android_coreclr_aar.sh
mkdir -p samples/AndroidApp/app/libs
cp artifacts/android/StArray.ModManager.Android.net11-coreclr-arm64.aar samples/AndroidApp/app/libs/
cd samples/AndroidApp
"$BASH" ./gradlew :app:assembleDebug
```

将 `app/build/outputs/apk/debug/app-debug.apk` 安装到 Android API 26 及以上的 `arm64-v8a` 设备或模拟器上。打开应用（`com.starray.modmanager.sample`），点按 **Start** 并确认显示 `Running`，再点按 **Stop** 并确认显示 `Stopped`。应用从私有 `files/mods` 目录读取 Mod 包。启动失败时，在 `adb logcat` 中查看 ModManager、CoreCLR 和 `AndroidRuntime` 日志。

## 在已有应用中使用 AAR

1. 将 AAR 复制到应用模块的 `libs/`，在 Gradle 中声明本地文件依赖。最低 API 设为 26 或更高，并在支持的 ABI 中包含 `arm64-v8a`。按示例设置 `packaging.jniLibs.useLegacyPackaging = true`，在安装时解包原生库。
2. 在合并后的 Manifest 中确认 AAR 声明的 `mono.MonoRuntimeProvider`。该 provider 在 Activity 启动前初始化 CoreCLR，保留 AAR 提供的声明和初始化流程。
3. 进程中持有一个桥接实例，在工作线程串行启动和停止。此示例没有 EGL 表面，默认关闭叠加层。[后台桥接](app/src/main/java/com/starray/modmanager/sample/ModManager.java) · [Activity](app/src/main/java/com/starray/modmanager/sample/MainActivity.java)

```java
var sdk = new com.starray.modmanager.AndroidEglSmmBridge();
String result = sdk.configure(applicationContext, "mods", "mod-manager", "imgui", false);
```

三个路径依次指定 Mod 包、禁用列表 `disabled.json` 和布局 `imgui.ini` 的目录。可传绝对路径，相对路径以应用的 `getFilesDir()` 为基准，传 `null` 使用上面的默认值。只加载可信目录中的 Mod。启动无需游戏专属标记。旧的 `start(context, modDirectory)` 默认开启 EGL。

再次调用 `configure` 即可切换配置。修改 Mod 或状态目录会先停止再重建宿主，启动失败时需重新配置。单独修改布局目录或调用 `setEglEnabled(boolean)` 会保留已加载的 Mod。关闭 EGL 时不会创建布局目录。用 `getState()` 查询 `Running` 或 `RunningEgl`，用 `stop()` 释放资源。EGL 启用失败后可查询宿主是否仍在运行。

绘制过叠加层后，请在帧外、原 EGL 上下文仍为当前上下文时切换或关闭。多个上下文时，先暂停提交帧，在各自的渲染线程调用 `releaseCurrentContext()`，再切换或停止。不要从 Mod 回调调用生命周期方法。

启用 EGL 只负责绘制，不会自动截获 Unity 的触摸。由 Unity 输入层把单指事件转发给 `sendTouch(x, y, Screen.width, Screen.height, action)`，坐标原点在左上角，`action` 为按下 `0`、移动 `1`、抬起 `2`、取消 `3`。Unity Android C# 可通过 Java 桥接对象调用 `Call<bool>("sendTouch", ...)`。转发完整的按下、移动和抬起序列；返回 `false` 表示 EGL 帧尚未建立或界面已关闭。

启动或停止失败时，Java 桥接返回带 `Error: ` 前缀的字符串，并将托管异常记录到 `StArray.ModManager` 日志。示例在 Activity 中显示失败信息。在 Android API 31 的 ARM64 真机 JEF-AN00 上，Debug APK 已通过 Start 和 Stop 加载及卸载 `HelloMod`。[Android 接入](../../docs/zh/ANDROID.md)
