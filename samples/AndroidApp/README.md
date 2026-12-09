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
3. Create one `com.starray.modmanager.AndroidModManager` for the process. Serialize `start(applicationContext, null)`, `getState()` and `stop()` on a worker thread. A `null` Mod directory uses `files/mods`. Render status changes on the main thread. [Background bridge](app/src/main/java/com/starray/modmanager/sample/ModManager.java) · [Activity](app/src/main/java/com/starray/modmanager/sample/MainActivity.java)

Java bridge startup and shutdown failures return a string with the `Error: ` prefix and log the managed exception under `StArray.ModManager`. The sample displays the failure in the Activity. On the ARM64 JEF-AN00 running Android API 31, the Debug APK loaded and unloaded `HelloMod` across Start and Stop. [Android integration](../../docs/en/ANDROID.md)
