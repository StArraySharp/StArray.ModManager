# 用 Linux `LD_PRELOAD` 启动无界面 Host

[English](README.md)

此实验示例在 Linux ELF 进程启动时加载原生库。原生库通过工作线程调用 .NET `hostfxr`，在同一进程启动无界面的 `ModManagerHost`。已托管 .NET 的应用可在自己的托管代码中直接接入 `ModManagerHost`。

在 Linux x64 上安装仓库所需的 .NET SDK、.NET 10 运行时、CMake 和 C++17 编译器，再从仓库根目录运行。将 `<version>` 替换为已安装的 hostfxr 版本，将 `./target-app` 替换为你控制的原生可执行文件。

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

如果 .NET 安装在其他位置，请将 `MODMANAGER_HOSTFXR` 指向 `libhostfxr.so` 的实际绝对路径。将发布输出放在 `MODMANAGER_PRELOAD_DIR` 下的 `managed/` 中。Host 从同一目录下的 `mods/` 加载 Mod，将数据写入 `data/`，并将托管诊断写入 `preload.log`。原生引导的启动错误写入标准错误流。

能控制退出流程的原生宿主可以在启动完成后调用导出的 `starray_modmanager_stop()`。预加载库和 .NET 运行时应保持加载直至进程退出。

如需添加图形覆盖层，宿主须显式接入 GLX、EGL 或 Vulkan，并提供覆盖原生调用线程的协调器。[图形接入](../../docs/zh/GRAPHICS.md)
