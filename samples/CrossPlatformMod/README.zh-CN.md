# 跨平台 Mod 示例

[English](README.md)

Mod 通过 `LibraryImport` 调用随包分发的 C 库，报告会显示 `Native library: 19 + 23 = 42`。桌面版和 Android 版共用 Mod 入口，ID 都是 `example.cross-platform`。加载时调用当前平台的 API，并将结果写入 Mod 私有数据目录的 `platform.txt`。[Mod 入口](Plugin.cs)

| 平台 | 调用的 API |
| --- | --- |
| Windows | Win32 的 `GetTickCount64` |
| Linux（glibc） | libc 的 `getuid` |
| macOS | libSystem 的 `getuid` |
| Android | 通过宿主的 Android 绑定调用 `Build.VERSION.SdkInt`、`Application.Context.PackageName` 和 `Log.Info`。可选的 Java 类读取 `Build.MANUFACTURER`。 |

Linux 和 Android 会先复用动态链接器可见的已映射库，再查找 Mod DLL 同目录和包内的 `runtimes/<rid>/native/`。Android 会将需要从包内加载的原生库复制到 `Context.CacheDir/mod-native`。各 Mod 的私有库应使用独有名称。替换已映射的库后，重启宿主进程才能加载新版本。

## 桌面

安装 CMake 和当前平台的 C 编译器，在仓库根目录用 Bash 执行。三个桌面平台共用同一个 `net10.0` DLL，调用前会判断当前操作系统。[桌面实现](Platform.Desktop.cs)

```bash
out=build/cross-platform-mod
package="$out/desktop/Mods/CrossPlatformMod"
cmake -S samples/CrossPlatformMod/native -B "$out/native-desktop" -DCMAKE_BUILD_TYPE=Release
cmake --build "$out/native-desktop" --config Release
cmake --install "$out/native-desktop" --config Release --prefix "$PWD/$package"
dotnet build samples/CrossPlatformMod -c Release
cp samples/CrossPlatformMod/bin/Release/net10.0/CrossPlatformMod.dll "$package/"
dotnet run --project samples/CliHost -c Release -- --base "$PWD/$out/desktop" --once
```

结果在 `build/cross-platform-mod/desktop/ModData/<Mod ID 哈希>/platform.txt`。

## Android

安装仓库要求的 .NET Android workload、CMake 和 Android NDK，并将 `ANDROID_NDK_HOME` 设为 NDK 目录。在 API 26 及以上的 ARM64 真机上，用 Android EGL Hook 示例的 **Add Mod** 导入 ZIP，再启动宿主。也可以解包到 AAR 示例应用的私有目录 `files/mods/CrossPlatformMod/`。[Android 实现](Platform.Android.cs) · [EGL 示例](../AndroidEglHook/README.zh-CN.md) · [AAR 示例](../AndroidApp/README.zh-CN.md)

```bash
out=build/cross-platform-mod
package="$out/android-package"
cmake -S samples/CrossPlatformMod/native -B "$out/native-android" \
  -DCMAKE_TOOLCHAIN_FILE="$ANDROID_NDK_HOME/build/cmake/android.toolchain.cmake" \
  -DANDROID_ABI=arm64-v8a -DANDROID_PLATFORM=android-26 -DCMAKE_BUILD_TYPE=Release
cmake --build "$out/native-android" --config Release
cmake --install "$out/native-android" --config Release --prefix "$PWD/$package"
dotnet build samples/CrossPlatformMod -c Release -p:BuildAndroidMod=true
cp samples/CrossPlatformMod/bin/Release/net11.0-android/CrossPlatformMod.dll "$package/"
(cd "$package" && zip -FS ../CrossPlatformMod-Android.zip CrossPlatformMod.dll libcrossplatformmod_native.so)
```

要试用可选 DEX，请安装 JDK 17、Android SDK API 36 和 Build Tools 36.0.0，并将 `ANDROID_HOME` 设为 SDK 目录。复制上一步生成的 ZIP，将原始 DEX 加入根目录，再导入副本。两个包共用同一个 Mod ID，每次选其中一个加载。[Java 源码](java/DeviceInfo.java)

```bash
out=build/cross-platform-mod
mkdir -p "$out/java" "$out/android-dex"
javac --release 8 -classpath "$ANDROID_HOME/platforms/android-36/android.jar" \
  -d "$out/java" samples/CrossPlatformMod/java/DeviceInfo.java
java -cp "$ANDROID_HOME/build-tools/36.0.0/lib/d8.jar" com.android.tools.r8.D8 \
  --min-api 26 --lib "$ANDROID_HOME/platforms/android-36/android.jar" \
  --output "$out/android-dex" \
  "$out/java/com/starray/modmanager/samples/crossplatform/DeviceInfo.class"
cp "$out/CrossPlatformMod-Android.zip" "$out/CrossPlatformMod-WithDex.zip"
zip -j "$out/CrossPlatformMod-WithDex.zip" "$out/android-dex/classes.dex"
```

Mod 在 Android EGL Hook 中加载后，点按 EGL 画面上方的 **Test Android OnClick**。Android 通过现有绑定为 `Button.Click` 提供的监听器回调 C#，按钮会显示点击次数。宿主通过 `IModContext.Services` 提供控件容器。Mod 在 Android UI 线程添加和移除按钮，并在卸载时取消订阅。AAR 示例只运行平台 API 演示。[C# 点击回调](Platform.Android.cs) · [EGL 宿主](../AndroidEglHook/MainActivity.cs)

用 `adb -d logcat -d -s CrossPlatformMod` 查看平台报告和点击事件。DLL 和原生库即可运行按钮演示。带上 DEX 时，报告还会包含独立的 `Optional DEX manufacturer: …`。类加载器以宿主的类加载器为父加载器，调用结束后释放托管侧的 Java 引用。[Android Mod API](../../docs/zh/ANDROID.md#mod-使用-android-api-和可选-dex)
