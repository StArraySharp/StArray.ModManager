# Cross-platform Mod

[简体中文](README.zh-CN.md)

The shared Mod entry writes `platform.txt` to its private data directory. Both builds use the Mod ID `example.cross-platform`. [Plugin.cs](Plugin.cs)

| Target | Platform API |
| --- | --- |
| Windows | `GetTickCount64` from Win32 |
| Linux (glibc) | `getuid` from libc |
| macOS | `getuid` from libSystem |
| Android | `Build.VERSION.SdkInt`, `Application.Context.PackageName` and `Log.Info` from the host's Android bindings. An optional Java class reads `Build.MANUFACTURER`. |

## Desktop

Run from the repository root in Bash. The same `net10.0` DLL checks the OS before calling the native API. [Desktop implementation](Platform.Desktop.cs)

```bash
dotnet build samples/CrossPlatformMod -c Release
mkdir -p build/cross-platform-mod/desktop/Mods/CrossPlatformMod
cp samples/CrossPlatformMod/bin/Release/net10.0/CrossPlatformMod.dll build/cross-platform-mod/desktop/Mods/CrossPlatformMod/
dotnet run --project samples/CliHost -c Release -- --base "$PWD/build/cross-platform-mod/desktop" --once
```

Look for `platform.txt` under `build/cross-platform-mod/desktop/ModData/<mod-id-hash>/`.

## Android

Install the repository's .NET Android workload. Build the Android target and import just the output DLL with **Add Mod** in a current Android EGL Hook sample on an ARM64 Android API 26+ device. Scan or start the Host to load it. The same package can be placed in the AAR sample's private `files/mods/CrossPlatformMod/` directory. [Android implementation](Platform.Android.cs) · [Android EGL Hook](../AndroidEglHook/README.md) · [Android AAR sample](../AndroidApp/README.md)

```bash
dotnet build samples/CrossPlatformMod -c Release -p:BuildAndroidMod=true
# Output: samples/CrossPlatformMod/bin/Release/net11.0-android/CrossPlatformMod.dll
```

To try the optional Java class, use JDK 17, Android SDK API 36 and Build Tools 36.0.0. Set `ANDROID_HOME` to the SDK path. Build a ZIP with the DLL and raw DEX at its root, then import that ZIP instead of the DLL. Use either package at a time because they share the same Mod ID. [DeviceInfo.java](java/DeviceInfo.java)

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

When the Mod loads in Android EGL Hook, tap **Test Android OnClick** above the EGL surface. Android calls the listener supplied by the existing binding for `Button.Click`, and the C# handler counts taps on the button. The host supplies the control container through `IModContext.Services`. The Mod adds and removes its button on the Android UI thread and unsubscribes during unload. The AAR sample runs the platform probe without a control container. [C# click handler](Platform.Android.cs) · [EGL host](../AndroidEglHook/MainActivity.cs)

Use `adb -d logcat -d -s CrossPlatformMod` to read the platform report and click events. The button works with just the DLL. Adding the DEX includes the separate `Optional DEX manufacturer: …` report. The loader is scoped to that call and uses the app's class loader as its parent. [Android Mod API](../../docs/en/ANDROID.md#android-apis-and-optional-dex-for-mods)
