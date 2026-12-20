# Migrating from 1.x to 2.0

[简体中文](../zh/MIGRATION.md)

Back up mods and settings. Install matching host and manager builds in a fresh directory, rebuild mods, then verify loading and unloading one mod at a time. The legacy updater uses [version.json](../../version.json) for 1.0.6. Keep 2.0 deployment separate.

| Area | Action in 2.0 |
| --- | --- |
| Entry and lifetime | Declare the assembly-level `ModEntryPoint` attribute or provide a `mod.json` manifest. Implement `IContextualModPlugin` for services and data paths. Register resources with `context.Own`. See [Hello Mod](../../samples/HelloMod/README.md). |
| Drawing | `IModPlugin` no longer invokes `OnBackgroundGUI` or `OnForegroundGUI`. Draw overlays in the host render frame and load fonts and icons in the host. See [graphics integration](GRAPHICS.md). |
| Settings | Implement `IModSettings.OnGui()` for the settings panel and `IPersistentModSettings` for persistence. The host checks the data directory for `settings.json` first and falls back to the mod directory if absent. |
| Hooks | Migrate attributes and the source generator using the [hook guide](HOOKS.md). Supply hook services and a [coordinator](SEAM.md) covering all callers. |
| Logging | Register host diagnostics with `UseDiagnostics`. The host handles file output and rotation. |
| Android updates | The [EGL sample](../../samples/AndroidEglHook/README.md) activates a local manager DLL and falls back if loading fails. The updater handles downloads, signature verification and atomic replacement. |

Only one `ModManagerHost` can be active per process. Build a new instance after stopping. If cleanup fails with resources still held, retry `StopAsync` on the original instance. Unity sessions and the global Seam coordinator also have process-wide constraints.

[Unity tests](UNITY.md) have limited Player coverage. The [iOS sample](../../samples/iOSApp/README.md) requires a separate build, signing and JIT. Device validation is pending.
