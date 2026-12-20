# Seam native hooks

The Windows, Linux, Android, iOS sample, and Corehold backends use [Seam](https://github.com/StArraySharp/Seam) source through a `ProjectReference`. Use the .NET SDK specified by the root `global.json` and place the source under `external/Seam`.

## Set up the source

Initialize the pinned Seam submodule from the repository root.

```bash
git submodule update --init --recursive
```

## Install and release hooks

| Operation | Behavior |
| --- | --- |
| `PrepareUnManaged` / `PrepareManaged` | Prepares the relay and trampoline and exposes the original address or delegate. The entry bytes stay intact. |
| `Enable` / `Disable` | The first enable patches the entry point. Subsequent toggles switch the route atomically. |
| `Dispose` | Disables the route and retains the trampoline for later reactivation. |
| `Quiesce` | Disables the route and acquires an exclusive execution scope. Dispose the scope before calling `Release`. |
| `Release` | Restores the original entry bytes and frees resources. |

The first `Enable`, `Quiesce`, and `Release` require an `ISeamPatchCoordinator`. In a cooperating host, wrap every path that can execute the target entry point, relay, or trampoline in `EnterExecution()` from the same `SeamCooperativeCoordinator`. If the running application has unregistered native callers, the host needs a coordinator that covers those threads. Draining calls already inside the ModManager dispatcher is insufficient to exclude threads while the entry point is patched.

When mods use the ModManager hook factory, the process-wide dispatcher holds the delegates passed to Seam. Define native delegate types and their ABI parameter types in the host or an explicitly shared contract assembly to support mod reload. See [Corehold integration](COREHOLD.md) and [graphics integration](GRAPHICS.md).

## Verify the integration

Run the ModManager compatibility probe from the repository root. On Windows and Linux x64, it installs hooks on functions it owns and checks preparation and release for system graphics entry points. Windows needs a Vulkan loader and working DirectX device creation. Linux needs `libGL.so.1`, `libEGL.so.1`, and `libvulkan.so.1`. Verify actual installation on those graphics entry points in the host.

```bash
dotnet run --project tests/SeamCompatibilityProbe -c Release
```

For the upstream test suite, use the SDK specified in `external/Seam/global.json` and run `dotnet test tests/Seam.Tests/Seam.Tests.csproj -c Release` from that directory. See the [upstream Seam Android sample](../../external/Seam/samples/Seam.Sample.Android/README.md) for upstream test coverage and [Android integration](ANDROID.md) for ModManager device validation.
