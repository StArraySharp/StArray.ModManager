# Cross-platform Mod

[简体中文](README.zh-CN.md)

The Mod calls its own C library using `LibraryImport` and reports `Native library: 19 + 23 = 42`. The shared Mod entry writes `platform.txt` to its private data directory. Both builds use the Mod ID `example.cross-platform`. [Plugin.cs](Plugin.cs)

| Target | Platform API |
| --- | --- |
| Windows | `GetTickCount64` from Win32 |
| Linux (glibc) | `getuid` from libc |
| macOS | `getuid` from libSystem |
| Android | `Build.VERSION.SdkInt`, `Application.Context.PackageName` and `Log.Info` from the host's Android bindings. An optional Java class reads `Build.MANUFACTURER`. |

Linux and Android first reuse libraries already mapped and visible to the dynamic linker. The host then searches beside the Mod DLL and in the package's `runtimes/<rid>/native/` directory. Android loads package libraries from `Context.CacheDir/mod-native`. Use a unique name for each Mod's private libraries. Restart the host process to pick up a replacement for a library that is already mapped.

## Desktop

Run from the repository root in Bash with CMake and a C compiler for your platform. The same `net10.0` DLL checks the OS before calling the native API. [Desktop implementation](Platform.Desktop.cs)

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

Look for `platform.txt` under `build/cross-platform-mod/desktop/ModData/<mod-id-hash>/`.

## Android

Install the repository's .NET Android workload, CMake and the Android NDK. Set `ANDROID_NDK_HOME` to the NDK directory. Import the ZIP with **Add Mod** in the Android EGL Hook sample on an ARM64 Android API 26+ device, then start the host. For the AAR sample, extract the package to the app's private `files/mods/CrossPlatformMod/` directory. [Android implementation](Platform.Android.cs) · [Android EGL Hook](../AndroidEglHook/README.md) · [Android AAR sample](../AndroidApp/README.md)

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

To try the optional Java class, use JDK 17, Android SDK API 36 and Build Tools 36.0.0. Set `ANDROID_HOME` to the SDK path. Add the raw DEX to a copy of the package ZIP and import that copy. Use either package at a time because they share the same Mod ID. [DeviceInfo.java](java/DeviceInfo.java)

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

When the Mod loads in Android EGL Hook, tap **Test Android OnClick** above the EGL surface. Android calls the listener supplied by the existing binding for `Button.Click`, and the C# handler counts taps on the button. The host supplies the control container through `IModContext.Services`. The Mod adds and removes its button on the Android UI thread and unsubscribes during unload. The AAR sample runs the platform probe without a control container. [C# click handler](Platform.Android.cs) · [EGL host](../AndroidEglHook/MainActivity.cs)

Use `adb -d logcat -d -s CrossPlatformMod` to read the platform report and click events. The button works with the DLL and native library. Adding the DEX includes the separate `Optional DEX manufacturer: …` report. The loader is scoped to that call and uses the app's class loader as its parent. [Android Mod API](../../docs/en/ANDROID.md#android-apis-and-optional-dex-for-mods)
