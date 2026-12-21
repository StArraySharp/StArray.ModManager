# iOS device host

[简体中文](README.zh-CN.md)

The sample uses `Documents/StArray.ModManager` for `disabled.json`, `interface.json` and `imgui.ini`. The main window follows the safe area and keyboard. ImGui saves the layout of secondary windows.

Dear ImGui and Metal draw the launch screen. Sign and install the app, enable JIT for this process, then tap **Start after enabling JIT**. Creating `Documents/StArray.ModManager/mods` for the first time seeds Hello Mod. The panel shared with Android supports toggles, scanning, search, logs, interface preferences and settings exposed by mods. Tap search to open the system keyboard.

**Add Mod** imports a single managed DLL through the document picker without overwriting existing files. Copy multi-file mods into the directory above with Files and tap **Scan**. Only load trusted mods.

Use Python 3, .NET 11 SDK, Clang++, an iPhoneOS SDK and ImGui4NET 1.93.1 sources with the imgui submodule. Run from the repository root with a new output path.

```bash
python samples/iOSApp/build_app.py \
  --coreclr /path/to/libcoreclr.dylib \
  --bcl /path/to/microsoft.netcore.app.runtime.ios-arm64.11.0.1.nupkg \
  --clrjit /path/to/libclrjit.dylib \
  --imgui4net ../ImGui4NET \
  --sdk /path/to/iPhoneOS.sdk \
  --output artifacts/ios/ModManager-ImGui.app --ipa
```

The IPA is unsigned. Sign the Frameworks libraries and app. For split builds replace `--sdk` with `--executable <binary-from-main.mm> --imgui-dylib <libimgui.dylib>`. Include the Metal backend and ImGui4NET LP64 aliases in the library. With xtool SDK 27.1 and LLD 22 use `prepare_link_sdk.py <SDK> <new-directory>` to copy compatible linker stubs. Compile against the original SDK.

## Seam self-test

Open **Console → Settings → Test native hook** after starting. Look for `12 -> 36 -> 12` in the status and log. The probe verifies the callback, original call, disable and release on a private anonymous page. It does not validate signed dylibs, managed JIT pages or arm64e entry points.

Mods can obtain the sample's `INativeHookFactory` and process-wide `SeamCooperativeCoordinator` through `context.Services`. Only use targets fully coordinated by the host. Entire pages temporarily lose execute permission during installation and restoration. Wrap every possible call into those pages and trampolines in the same coordinator's `EnterExecution()` scope. Replace the coordinator for apps with independent native callers. The sample disables tiered compilation before CoreCLR starts for managed hooks. iOS may deny code changes even with JIT enabled.
