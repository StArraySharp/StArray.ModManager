# Run a headless Host with Linux `LD_PRELOAD`

[简体中文](README.zh-CN.md)

This experimental example loads a native library into a Linux ELF process at startup. The library calls .NET `hostfxr` on a worker thread to start a headless `ModManagerHost` in the same process. For an application that already hosts .NET, integrate `ModManagerHost` directly into its managed code.

Run from the repository root on Linux x64 with the repository's .NET SDK, the .NET 10 runtime, CMake, and a C++17 compiler. Replace `<version>` with the installed hostfxr version and `./target-app` with a native executable you control.

```sh
dotnet publish samples/LinuxPreload/managed/LinuxPreloadAgent.csproj \
  -c Release -r linux-x64 --self-contained false \
  -o artifacts/linux-preload/managed
cmake -S samples/LinuxPreload/native -B artifacts/linux-preload/build -DCMAKE_BUILD_TYPE=Release
cmake --build artifacts/linux-preload/build --config Release

MODMANAGER_PRELOAD_DIR="$PWD/artifacts/linux-preload" \
MODMANAGER_HOSTFXR="/usr/share/dotnet/host/fxr/<version>/libhostfxr.so" \
LD_PRELOAD="$PWD/artifacts/linux-preload/build/libstarray_modmanager_preload.so" \
./target-app
```

Point `MODMANAGER_HOSTFXR` to the absolute path of `libhostfxr.so` if .NET is installed elsewhere. Keep the publish output in `managed/` under `MODMANAGER_PRELOAD_DIR`. The Host reads mods from `mods/`, writes mod data to `data/`, and logs managed diagnostics to `preload.log` in the same directory. The native bootstrap reports startup errors to standard error.

A native host that controls shutdown can call the exported `starray_modmanager_stop()` once startup completes. Keep the preload library and the runtime loaded for the life of the process.

Adding a graphics overlay requires explicit GLX, EGL, or Vulkan integration and a host-provided coordinator covering native callers. [Graphics integration](../../docs/en/GRAPHICS.md)
