# Android EGL Hook sample

[简体中文](README.zh-CN.md)

This .NET for Android app draws an interactive Mod Manager over an OpenGL ES 3 surface. The app clears its own frame, then calls an app-owned `eglSwapBuffers` forwarder. The Seam callback draws the manager with `ImGuiFrameSink` and calls the original function to present both layers.

The sample owns every caller of its forwarding function and uses `SeamCooperativeCoordinator` to coordinate patching. The system `libEGL.so` export is called through the forwarder. Integrations that patch the system export need coordination covering all native callers. [Graphics integration](../../docs/en/GRAPHICS.md)

## Run on a device

Use the repository's .NET SDK, Android workload, and JDK, plus an Android NDK that supports `-fpatchable-function-entry`. Use an ARM64 Android device with API 26 or higher and OpenGL ES 3 support. Set `NDK_CLANG` to the NDK's `toolchains/llvm/prebuilt/<host>/bin/clang` executable (`clang.exe` on Windows).

The pinned ImGui4NET native libraries use 4 KB alignment. Run this sample on a device with 4 KB pages.

Run from the repository root.

```bash
dotnet build src/StArray.ModManager.Android -c Release -r android-arm64
dotnet build samples/AndroidEglHook -c Release "-p:NdkClang=$NDK_CLANG"
adb -d install -r samples/AndroidEglHook/bin/Release/net11.0-android/com.starray.modmanager.eglhook-Signed.apk
adb -d shell am start -n com.starray.modmanager.eglhook/.MainActivity
adb -d logcat -d -s ModManagerEglSample
```

Open **Mod List** to start or stop the Host, scan for installed Mods, and change their enabled state. The table shows each Mod's load state and version when loaded. Tap a Mod name to show its details. **Add Mod** opens Android's file picker. Choose a Mod entry DLL or a ZIP with its entry DLL, optional `mod.json`, and private dependencies. The sample imports packages into its private `files/mods` directory and keeps existing packages with the same name. Imports are limited to 128 MB and ZIP packages to 4096 entries.

The sample saves the enabled selection and restarts a running Host when that selection changes. **Console → Log** shows timestamped lifecycle and error messages. **Console → Settings** shows the Mod directory and saves the UI scale, scrollbar width, and slider handle size. Tap the title arrow to collapse or expand the window, or drag the title bar to move it. [Manager panel](../../src/StArray.ModManager.Android.Manager/ModManagerPanel.cs) · [EGL drawing and hook](EglFrame.cs) · [Android setup](../../docs/en/ANDROID.md)

## Manager module

The APK owns EGL, touch routing, Android services and the V1 entry contract. The separate `StArray.ModManager.Android.Manager.dll` owns the manager window, package import, settings and host controls. Build it with `dotnet build src/StArray.ModManager.Android.Manager -c Release`. A trusted updater can verify a release and atomically place this DLL at `files/manager-update/StArray.ModManager.Android.Manager.dll`. Restart the app process to activate it. The sample falls back to the built-in module if the DLL cannot be loaded or its factory cannot be activated. The APK supplies all managed and native dependencies. The sample exposes local activation and leaves download and signature verification to the updater. [Module selection](ManagerModule.cs)

## Mod settings

A loaded Mod that implements `IModSettings` gets a **Settings** button beside its entry in **Mod List**. Its `OnGui()` draws into the active window using the sample's shared ImGui4NET assembly. Implement `IPersistentModSettings` to add **Save** and define how to read and write settings. The Host writes to the Mod's private data directory as `settings.json` and restores it before `OnLoad`. If there is no saved copy, a settings file in the discovered package can supply defaults. [Settings interfaces](../../src/StArray.ModManager/Runtime/IModSettings.cs)

## Touch routing

Tap **Search Mods** in **Mod List** to enter text with the Android keyboard. The host adapts the ImGui4NET Android template's `SurfaceView` and `InputConnection`. The IME owns composing text and sends committed Unicode, Backspace, Delete and Enter to the current ImGui context. The same bridge serves Mod settings widgets such as `InputText`. The EGL session survives keyboard-induced resizes. The sample uses a system CJK font when available. [IME adapter](ImGuiSurfaceView.cs)

The `SurfaceView` receives Android `MotionEvent` events and tracks one pointer by ID. The sample maps view coordinates to framebuffer pixels and calls `ImGuiFrameSink.SendInput` to queue touch position and primary button events. Both lift and cancellation release the button. A `Choreographer` callback redraws each frame with the same ImGui context while the Surface is available. The Surface callback stops drawing and releases the hook and ImGui resources before destroying EGL.

The sample's whole Surface handles touch. When adding the panel to an app with its own gestures, pick the overlay or app on the initial press and keep routing that pointer to the same owner until release or cancellation. Use the visible overlay bounds for hit testing if touch has no prior hover position. [Android input and Surface lifecycle](MainActivity.cs)
