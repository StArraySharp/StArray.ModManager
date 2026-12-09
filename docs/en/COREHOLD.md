# Windows Corehold integration

The Corehold entry point supports Windows x64. [Corehold](https://github.com/StArraySharp/Corehold) starts .NET 10 and loads ModManager in the application process. The host starts in headless mode by default.

## Build and deploy

Set up the [.NET SDK and Seam source](SEAM.md), then publish the entry point from the repository root:

```bash
dotnet publish src/StArray.ModManager.Windows/Bootstrap/Corehold/StArray.ModManager.Windows.Corehold.csproj \
  -c Release -r win-x64 --self-contained false -o artifacts/corehold/managed
```

Install Corehold in the application directory. Copy the complete publish output into `Corehold/managed/` and the .NET 10 Windows x64 Runtime into `Corehold/runtime/`. Copy the [example configuration](../../samples/CoreholdConfig/corehold.json) to `Corehold/corehold.json`. Place each mod and its dependencies under `Corehold/mods/<ModName>/`.

- `runtime_path`, `coreclr_path`, and `target_assembly_path` are relative to the application root resolved by Corehold. Point `target_assembly_path` at `Corehold/managed/StArray.ModManager.Windows.Corehold.dll`.
- Set `entry_point_method` to `StArray.ModManager.Windows.Bootstrap.CoreholdEntry.Entry`. Its native signature is `int __cdecl Entry(int argc, void* argv)`. It copies the UTF-8 arguments and starts the host before returning. `argv` comes from `entrypoint_string_args` and begins with the first user argument.
- When Corehold starts the CLR directly and hostpolicy component resolution is unavailable, the mod loader probes the mod package. Put additional managed DLLs alongside the mod DLL. Place native dependencies in a package probe path or register a native library resolver.

## Startup arguments

Relative argument paths resolve against `COREHOLD_TARGET_DIR`, which defaults to the entry assembly directory.

| Argument | Default and purpose |
| --- | --- |
| `--mods <path>` | `../mods`. Repeat to add search roots, or pass a search root as the first positional argument. |
| `--data <path>` | `../data`. Each mod gets its own subdirectory. |
| `--install <path>` | `../mods`. Records the intended installation directory. |
| `--log <path>` / `--no-log` | Appends to `../logs/modmanager.log` by default. Choose at most one of these options. |
| `--graphics <mode>` | `none`. Other modes are `gl` (WGL), `dx11`, `dx12`, `directx` (DX11 + DX12), and `all`. |
| `--hidden` | Hides the status panel while the graphics driver remains active. |
| `--unity` | Attaches to a running Unity runtime and provides Unity services to mods. |
| `--unity-gchandles <abi>` | Requires `--unity`. Defaults to `legacy`. Choose `pointer` for IL2CPP versions with pointer-sized GC handles. |

Unity needs to initialize during the wait window, which defaults to 10 seconds. See [Unity integration](UNITY.md) for Update dispatch and the GC handle ABI.

## Graphics and native hooks

If you use graphics or other native hooks, call `ConfigurePatching` once through the same assembly and type before `Entry`. Keep the callbacks and host state valid for the life of the process. `enterPatch` must ensure that no thread is executing the affected entry point, relay, or trampoline and maintain that exclusion until `leavePatch`. The operation values are `Install=0`, `Remove=1`, and `Quiesce=2`. Both callbacks return `0` on success. See [Seam coordination](SEAM.md).

```c
int __cdecl enterPatch(void* state, void* address, int length, int operation, void** lease);
int __cdecl leavePatch(void* state, void* lease);
int __cdecl ConfigurePatching(void* enterPatch, void* leavePatch, void* state);
```

The ImGui panel shows host status and loaded mods. DX12 requires the DIRECT queue associated with the swap chain. Attach before swap-chain creation or have a cooperating host explicitly bind an existing swap chain to its queue. Corehold startup arguments select the graphics API. See [graphics integration](GRAPHICS.md).

## Soft shutdown and diagnostics

A cooperating host can retrieve the cdecl methods `Shutdown()`, `Resume()`, `GetState()`, and `GetLastError(buffer, capacity)` from the same type. Corehold automatically calls `Entry`. The host schedules any stop or resume calls. Call lifecycle methods outside the loader lock, graphics callbacks, and mod lifecycle callbacks.

- `Shutdown` pauses drawing, releases frontend resources, and stops mods and the host. CoreCLR and the native dispatcher stay resident. `Resume` uses the stored arguments to create a new host and rescan mods.
- The render thread cleans up WGL resources while the owning GL context is current. Shutdown from a worker thread waits up to 5 seconds for that step. On timeout, the host retains the resources. Retry `Shutdown` once the render thread is active and resume after cleanup succeeds.
- `GetState` returns `NotStarted=0`, `Starting=1`, `Running=2`, `Stopping=3`, `Stopped=4`, or `Faulted=5`. `GetLastError(0, 0)` returns the UTF-8 buffer size including the NUL terminator. Allocate that buffer and call again to read the message.
- For reloadable mods, define native delegates and their ABI parameter types in the host or an explicitly shared contract assembly so the old mod load context can be collected.
