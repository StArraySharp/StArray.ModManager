# Integration samples

[简体中文](INTEGRATIONS.zh-CN.md)

| Sample | What it shows |
| --- | --- |
| [HeadlessHost](HeadlessHost/README.md) | Embed a `ModManagerHost` in a .NET application and load a sample mod. |
| [HelloMod](HelloMod/README.md) | Declare a mod entry point and register a resource for cleanup on unload. |
| [CrossPlatformMod](CrossPlatformMod/README.md) | Share a Mod entry across desktop and Android, call platform APIs, and optionally load a Mod-owned DEX. |
| [CliHost](CliHost/README.md) | Run a headless command-line host on Windows, Linux, or macOS. |
| [CoreholdConfig](CoreholdConfig/README.md) | Configure the Windows x64 Corehold entry point and runtime paths. |
| [LinuxPreload](LinuxPreload/README.md) | Start a headless host in a Linux process through `LD_PRELOAD` and `hostfxr`. |
| [ExistingImGui](ExistingImGui/README.md) | Embed the shared manager in a host-owned frame and choose state and layout directories. |
| [AndroidApp](AndroidApp/README.md) | Start and stop ModManager from a standalone Java Android app using the preview CoreCLR AAR. |
| [AndroidEglHook](AndroidEglHook/README.md) | Manage Mods in a touch-enabled ImGui window over an Android app's EGL frame. |
| [iOSApp](iOSApp/README.md) | Run an iOS ARM64 CoreCLR host with a touch-operated ImGui and Metal panel and system keyboard search. |

For native graphics hooks, Unity runtime reflection, and Android hosting details, see the integration guides. [Graphics](../docs/en/GRAPHICS.md) · [Unity](../docs/en/UNITY.md) · [Android](../docs/en/ANDROID.md)
