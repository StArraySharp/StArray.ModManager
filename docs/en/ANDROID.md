# Android integration

The Android library targets ARM64 applications on API 26 or later using `net11.0-android` and CoreCLR (`UseMonoRuntime=false`). A .NET for Android host can reference the platform project directly. Java and Kotlin apps can use the preview CoreCLR AAR. Verify runtime startup and bridge calls on an ARM64 Android device before using it in an application.

## Build and package

Install .NET SDK 11.0.100 as selected by the repository's `global.json`, its matching Android workload, and JDK 17. The current workload builds the AAR with Android SDK API 37. The Gradle consumer sample uses API 36. [Seam setup](SEAM.md)

Run these commands from the repository root. On Windows, use MSYS2 Bash.

```bash
dotnet build src/StArray.ModManager.Android/StArray.ModManager.Android.csproj -c Release -r android-arm64
"$BASH" tools/package_android_coreclr_aar.sh
```

Pass `-p:AndroidSdkDirectory` and `-p:JavaSdkDirectory` to the library build to specify tool locations. The packaging script reads `ANDROID_SDK_DIRECTORY` and `JAVA_SDK_DIRECTORY` and uses `jar`, `zip` and `unzip`. [Packaging script](../../tools/package_android_coreclr_aar.sh)

The library build writes managed assemblies and a manifest-only AAR to `src/StArray.ModManager.Android/bin/Release/net11.0-android/android-arm64/`. A .NET for Android host should use a `ProjectReference`. When distributing binaries, include the managed dependencies and keep the basic AAR alongside the Android platform DLL. The packaging script publishes a separate bootstrap application and assembles `artifacts/android/StArray.ModManager.Android.net11-coreclr-arm64.aar`. The preview contains the Java bridge and Java.Interop classes in `classes.jar`, managed files in `assets/starray-modmanager/managed/`, and runtime libraries in `jni/arm64-v8a/`. A Mono variant requires its own matching runtime pack and bootstrap. The preview build currently ships CoreCLR only.

## .NET for Android host

```csharp
using StArray.ModManager.Android.Hosting;

await using var host = AndroidHostServices.CreateBuilder(context).Build();
await host.StartAsync();
// Run the application.
await host.StopAsync();
```

The defaults are the app-private `FilesDir/mods` and `FilesDir/mod-data` directories and the `StArray.ModManager` log tag. Use `modDirectory` to specify a filesystem path or `.AddModDirectory(...)` to add directories. For a `content://` URI obtained through SAF, copy the package to a directory the app controls or use a custom Mod source. Services passed through `applicationServices` take precedence over the lazy Seam `INativeHookFactory`. To integrate Unity, pass the Unity session as application services and explicitly share the backend assembly. [Unity backend](UNITY.md)

## Android APIs and optional DEX for Mods

An Android Mod can target `net11.0-android` and call bindings such as `Android.App` and `Android.Content`. The host shares `Mono.Android`, `Java.Interop`, and the Android ModManager assembly. Ship the entry DLL and its private dependencies.

When a Mod needs additional Java classes, build one raw `classes.dex` with D8 and put it next to the entry DLL. Use a Mod-specific package name and keep host-provided Java interfaces as compile-time dependencies. The regular Mod loader does not scan for or load DEX files.

```csharp
using StArray.ModManager.Android.Interop;

// context is the IModContext passed to IContextualModPlugin.OnLoad.
var dex = File.ReadAllBytes(Path.Combine(context.ModDirectory, "classes.dex"));
var loader = context.Own(AndroidModDex.Load(dex));
using var entry = loader.LoadClass("com.example.mymod.Entry");
```

Each call creates its own `InMemoryDexClassLoader` with the app's class loader as the default parent. Parent classes take precedence. Unregister Java callbacks and release retained objects in `OnUnload` so the loader can be collected. This API loads ordinary Java classes. Generated .NET for Android callback wrappers still require registration through the host build. [AndroidModDex](../../src/StArray.ModManager.Android/Interop/AndroidModDex.cs)

## Java and Kotlin app integration

The standalone Java sample shows how an Activity starts and stops a headless ModManager host on a worker thread. Copy the packaged AAR to `samples/AndroidApp/app/libs/StArray.ModManager.Android.net11-coreclr-arm64.aar` and follow the sample's Gradle build instructions. [Android app sample](../../samples/AndroidApp/README.md)

For your own app, place the same AAR in `app/libs/` and declare the dependency, minimum API level, and ARM64 ABI in the application module's `build.gradle`.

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

The AAR manifest supplies the `mono.MonoRuntimeProvider` declaration. Let Gradle merge it into the app manifest so the provider initializes CoreCLR. Keep one `com.starray.modmanager.AndroidEglSmmBridge` per process. Call `configure(applicationContext, modDir, stateDir, imGuiDir, enableEgl)` to set paths and EGL mode, and `getState()` to check the host. EGL does not capture Unity touch input; the host must forward pointer events with `sendTouch(x, y, width, height, action)`. Release active overlay resources between frames on the owning EGL threads before switching or stopping. See the [Java example and integration instructions](../../samples/AndroidApp/README.md).

Place a Mod's private managed dependencies next to its entry DLL. The Android CoreCLR bootstrap uses its APK assembly store and the Mod loader resolves private dependencies from that Mod's directory. The Java bridge reports managed Start and Stop errors as `Error: …` and logs the exception under `StArray.ModManager`.

## Activity, Surface and graphics

The Android EGL sample uses an app-owned swap forwarder to draw the Mod Manager window on an OpenGL ES surface. [Android EGL Hook sample](../../samples/AndroidEglHook/README.md)

```csharp
using StArray.ModManager.Android.Interop;

// On the UI thread, after the Activity has been created.
var lifecycle = new AndroidLifecycleBridge(activity, OnActivity, OnSurface, ReportError);
lifecycle.ObserveSurface(existingSurfaceView.Holder);
// OnDestroy, after the renderer retires the surface.
lifecycle.Dispose();
```

The bridge observes an existing Activity and Surface. Create a new bridge after Activity recreation. An `OnActivity` argument of `null` indicates pause or detachment. An `AndroidSurfaceState.NativeWindow` value of zero indicates Surface detachment. A nonzero value is a borrowed `ANativeWindow*` valid until the next Surface notification or bridge disposal. For use across notifications, call `AndroidNativeWindow.Acquire(state.NativeWindow)` inside the callback and release the acquired reference after renderer cleanup. Clean up GPU resources on the thread that owns the context. Holding a window reference cannot extend the EGL context lifetime. If Surface cleanup fails, the bridge retains the window references so the caller can retry `ObserveSurface` or `Dispose`. The application controls when to stop the Host.

Use `AndroidGraphicsHooks.CreateEgl` or `CreateVulkan` to opt into graphics hooks. EGL uses `libEGL.so`, while Vulkan uses `libvulkan.so`. Install Vulkan hooks before instance and device creation to capture the required metadata. The app supplies touch and IME integration and can pass the `ANativeWindow*` to the ImGui4NET Android backend. Deploy Seam as a managed dependency and supply an `ISeamPatchCoordinator` that covers every native caller before the first entry-point patch. Hook dispatch requires JIT and dynamic code. Disable and drain callbacks before teardown. NativeAOT, full trimming and on-device graphics behavior still need verification. [Graphics integration](GRAPHICS.md) · [Seam](SEAM.md)
