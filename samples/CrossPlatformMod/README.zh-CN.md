# 跨平台 Mod 示例

[English](README.md)

桌面版和 Android 版共用 Mod 入口，ID 都是 `example.cross-platform`。加载时调用当前平台的 API，并将结果写入 Mod 私有数据目录的 `platform.txt`。[Mod 入口](Plugin.cs)

| 平台 | 调用的 API |
| --- | --- |
| Windows | Win32 的 `GetTickCount64` |
| Linux（glibc） | libc 的 `getuid` |
| macOS | libSystem 的 `getuid` |
| Android | 通过宿主的 Android 绑定调用 `Build.VERSION.SdkInt`、`Application.Context.PackageName` 和 `Log.Info`。可选的 Java 类读取 `Build.MANUFACTURER`。 |

## 桌面

在仓库根目录用 Bash 执行。三个桌面平台共用同一个 `net10.0` DLL，调用前会判断当前操作系统。[桌面实现](Platform.Desktop.cs)

```bash
dotnet build samples/CrossPlatformMod -c Release
mkdir -p build/cross-platform-mod/desktop/Mods/CrossPlatformMod
cp samples/CrossPlatformMod/bin/Release/net10.0/CrossPlatformMod.dll build/cross-platform-mod/desktop/Mods/CrossPlatformMod/
dotnet run --project samples/CliHost -c Release -- --base "$PWD/build/cross-platform-mod/desktop" --once
```

结果在 `build/cross-platform-mod/desktop/ModData/<Mod ID 哈希>/platform.txt`。

## Android

安装仓库要求的 .NET Android workload。构建 Android 目标后，在 API 26 及以上的 ARM64 真机上，用最新版 Android EGL Hook 示例的 **Add Mod** 导入输出的 DLL，再扫描或启动宿主。也可以将文件放进 AAR 示例应用的私有目录 `files/mods/CrossPlatformMod/`。[Android 实现](Platform.Android.cs) · [EGL 示例](../AndroidEglHook/README.zh-CN.md) · [AAR 示例](../AndroidApp/README.zh-CN.md)

```bash
dotnet build samples/CrossPlatformMod -c Release -p:BuildAndroidMod=true
# 输出为 samples/CrossPlatformMod/bin/Release/net11.0-android/CrossPlatformMod.dll
```

要试用可选 DEX，请安装 JDK 17、Android SDK API 36 和 Build Tools 36.0.0，并将 `ANDROID_HOME` 设为 SDK 目录。将 DLL 和原始 DEX 放进 ZIP 根目录，再导入这个 ZIP。两个包共用同一个 Mod ID，每次选其中一个加载。[Java 源码](java/DeviceInfo.java)

```bash
out=build/cross-platform-mod
mkdir -p "$out/java" "$out/android-dex"
javac --release 8 -classpath "$ANDROID_HOME/platforms/android-36/android.jar" \
  -d "$out/java" samples/CrossPlatformMod/java/DeviceInfo.java
java -cp "$ANDROID_HOME/build-tools/36.0.0/lib/d8.jar" com.android.tools.r8.D8 \
  --min-api 26 --lib "$ANDROID_HOME/platforms/android-36/android.jar" \
  --output "$out/android-dex" \
  "$out/java/com/starray/modmanager/samples/crossplatform/DeviceInfo.class"
zip -j "$out/CrossPlatformMod-WithDex.zip" \
  samples/CrossPlatformMod/bin/Release/net11.0-android/CrossPlatformMod.dll \
  "$out/android-dex/classes.dex"
```

Mod 在 Android EGL Hook 中加载后，点按 EGL 画面上方的 **Test Android OnClick**。Android 通过现有绑定为 `Button.Click` 提供的监听器回调 C#，按钮会显示点击次数。宿主通过 `IModContext.Services` 提供控件容器。Mod 在 Android UI 线程添加和移除按钮，并在卸载时取消订阅。AAR 示例只运行平台 API 演示。[C# 点击回调](Platform.Android.cs) · [EGL 宿主](../AndroidEglHook/MainActivity.cs)

用 `adb -d logcat -d -s CrossPlatformMod` 查看平台报告和点击事件。按钮只需 DLL。带上 DEX 时，报告还会包含独立的 `Optional DEX manufacturer: …`。类加载器以宿主的类加载器为父加载器，调用结束后释放托管侧的 Java 引用。[Android Mod API](../../docs/zh/ANDROID.md#mod-使用-android-api-和可选-dex)
