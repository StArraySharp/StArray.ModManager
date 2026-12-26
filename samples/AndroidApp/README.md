# Android Gradle sample

[简体中文](README.zh-CN.md)

This standalone Java app demonstrates how to start and stop a headless ModManager Host through the preview CoreCLR AAR. The Activity displays the Host state. The app keeps the same bridge across Activity recreation and runs requests in sequence on a background thread.

## Build and run

Install JDK 17 and Android SDK API 36. The sample compiles and targets API 36 and uses the Gradle 8.13 Wrapper with Android Gradle Plugin 8.10.0. Set `ANDROID_HOME` to the SDK location or set `sdk.dir` in the sample's `local.properties`. To generate the AAR, also install the repository's .NET SDK and Android workload. [Android build requirements](../../docs/en/ANDROID.md)

Run from the repository root. On Windows, use MSYS2 Bash.

```bash
"$BASH" tools/package_android_coreclr_aar.sh
mkdir -p samples/AndroidApp/app/libs
cp artifacts/android/StArray.ModManager.Android.net11-coreclr-arm64.aar samples/AndroidApp/app/libs/
cd samples/AndroidApp
"$BASH" ./gradlew :app:assembleDebug
```

Install `app/build/outputs/apk/debug/app-debug.apk` on an `arm64-v8a` device or emulator running Android API 26 or later. Open the app (`com.starray.modmanager.sample`), tap **Start**, and check for `Running`. Tap **Stop** and check for `Stopped`. The app reads Mod packages from its private `files/mods` directory. Inspect `adb logcat` for ModManager, CoreCLR and `AndroidRuntime` messages if startup fails.

## Add the AAR to an existing app

1. Copy the AAR into the app module's `libs/` directory and declare a local file dependency in Gradle. Use `minSdk 26` or later and include `arm64-v8a` in the app's supported ABIs. Use `packaging.jniLibs.useLegacyPackaging = true` to extract the native libraries at install time, as the sample does.
2. Inspect the merged manifest for the AAR's `mono.MonoRuntimeProvider`. The provider starts CoreCLR before the Activity. Let the AAR supply this declaration and initialize the runtime.
3. Keep one bridge per process and serialize lifecycle calls on a worker. This sample has no EGL surface and starts headless. [Background bridge](app/src/main/java/com/starray/modmanager/sample/ModManager.java) · [Activity](app/src/main/java/com/starray/modmanager/sample/MainActivity.java)

```java
var sdk = new com.starray.modmanager.AndroidEglSmmBridge();
String result = sdk.configure(applicationContext, "mods", "mod-manager", "imgui", false);
```

The three directories hold trusted Mod packages, `disabled.json` and `imgui.ini`, respectively. Absolute paths are accepted. Relative paths resolve under `getFilesDir()` and `null` selects the defaults shown above. No game-specific marker is required. The legacy `start(context, modDirectory)` enables EGL.

Call `configure` again to change paths. Changing Mod or state directories stops and rebuilds the host. Configure again if startup fails. Changing only the layout directory or calling `setEglEnabled(boolean)` preserves loaded mods. Headless mode skips layout directory creation. Use `getState()` to check for `Running` or `RunningEgl` and `stop()` to release resources. After an EGL error check whether the host is still running.

After rendering, change or detach the overlay between frames with the original EGL context current. For multiple contexts, pause frame submission and call `releaseCurrentContext()` on each owning render thread first. Avoid lifecycle calls from Mod callbacks.

Enabling EGL only draws the overlay; it does not capture Unity touch input. Forward single pointer events from Unity's input layer with `sendTouch(x, y, Screen.width, Screen.height, action)`. Coordinates start at the top left. Use action `0` for down, `1` for move, `2` for up and `3` for cancel. Unity Android C# can call `Call<bool>("sendTouch", ...)` on the Java bridge. Forward the complete down, move and up sequence. `false` means no EGL frame is ready or the overlay is detached.

Java bridge startup and shutdown failures return a string with the `Error: ` prefix and log the managed exception under `StArray.ModManager`. The sample displays the failure in the Activity. On the ARM64 JEF-AN00 running Android API 31, the Debug APK loaded and unloaded `HelloMod` across Start and Stop. [Android integration](../../docs/en/ANDROID.md)
