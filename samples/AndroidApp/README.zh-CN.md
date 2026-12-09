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
3. 在进程中持有一个 `com.starray.modmanager.AndroidModManager`，在后台线程串行调用 `start(applicationContext, null)`、`getState()` 和 `stop()`。Mod 目录传 `null` 时使用 `files/mods`。在主线程更新状态界面。[后台桥接](app/src/main/java/com/starray/modmanager/sample/ModManager.java) · [Activity](app/src/main/java/com/starray/modmanager/sample/MainActivity.java)

启动或停止失败时，Java 桥接返回带 `Error: ` 前缀的字符串，并将托管异常记录到 `StArray.ModManager` 日志。示例在 Activity 中显示失败信息。在 Android API 31 的 ARM64 真机 JEF-AN00 上，Debug APK 已通过 Start 和 Stop 加载及卸载 `HelloMod`。[Android 接入](../../docs/zh/ANDROID.md)
