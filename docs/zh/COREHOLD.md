# Windows Corehold 接入

Corehold 入口适用于 Windows x64。它由 [Corehold](https://github.com/StArraySharp/Corehold) 启动 .NET 10，并在应用进程中加载 ModManager。默认以无界面模式运行。

## 构建与部署

准备 [.NET SDK 和 Seam 源码](SEAM.md)，在仓库根目录发布入口程序集：

```bash
dotnet publish src/StArray.ModManager.Windows/Bootstrap/Corehold/StArray.ModManager.Windows.Corehold.csproj \
  -c Release -r win-x64 --self-contained false -o artifacts/corehold/managed
```

在应用目录安装 Corehold，将完整发布输出复制到 `Corehold/managed/`，将 .NET 10 Windows x64 Runtime 部署到 `Corehold/runtime/`。把 [示例配置](../../samples/CoreholdConfig/corehold.json) 复制到 `Corehold/corehold.json`，把每个 Mod 及其依赖放入 `Corehold/mods/<ModName>/`。

- `runtime_path`、`coreclr_path`、`target_assembly_path` 都相对于 Corehold 解析的应用根目录。将 `target_assembly_path` 指向 `Corehold/managed/StArray.ModManager.Windows.Corehold.dll`。
- `entry_point_method` 为 `StArray.ModManager.Windows.Bootstrap.CoreholdEntry.Entry`。其原生签名为 `int __cdecl Entry(int argc, void* argv)`，在返回前复制 UTF-8 参数并启动 Host。`argv` 对应配置中的 `entrypoint_string_args`，从第一个用户参数开始。
- 在 Corehold 直接启动 CLR 的情况下，Mod 加载器会在 hostpolicy 组件解析服务不可用时改用包内探测。把附加托管 DLL 放在 Mod DLL 旁，把原生依赖放在包内探测路径，或配置原生库解析回调。

## 启动参数

参数中的相对路径以 `COREHOLD_TARGET_DIR` 为基准，默认使用入口程序集所在目录。

| 参数 | 默认值与用途 |
| --- | --- |
| `--mods <path>` | `../mods`。可指定多个搜索根，也可把第一个位置参数用作搜索根。 |
| `--data <path>` | `../data`。每个 Mod 使用独立子目录。 |
| `--install <path>` | `../mods`。记录安装目标路径。 |
| `--log <path>` / `--no-log` | 默认追加到 `../logs/modmanager.log`。二者互斥。 |
| `--graphics <mode>` | `none`。其他模式为 `gl`（WGL）、`dx11`、`dx12`、`directx`（DX11 + DX12）、`all`。 |
| `--hidden` | 隐藏状态面板，保持图形驱动运行。 |
| `--unity` | 附着到已运行的 Unity 并向 Mod 提供 Unity 服务。 |
| `--unity-gchandles <abi>` | 与 `--unity` 配合。默认 `legacy`，使用指针大小 GC handle 的 IL2CPP 版本选 `pointer`。 |

Unity 后端需要在等待窗口内完成初始化，默认最多等待 10 秒。Update 调度与 GC handle ABI 见 [Unity 接入](UNITY.md)。

## 图形与原生 Hook

需要图形或其他原生 Hook 时，在 `Entry` 前通过同一程序集和类型调用一次 `ConfigurePatching`。回调及宿主状态须在进程生命周期内有效。`enterPatch` 须保证没有线程在执行涉及的目标入口、relay 或 trampoline，并在 `leavePatch` 前保持这一条件。操作值为 `Install=0`、`Remove=1`、`Quiesce=2`，两种回调都用 `0` 表示成功。见 [Seam 协调约定](SEAM.md)。

```c
int __cdecl enterPatch(void* state, void* address, int length, int operation, void** lease);
int __cdecl leavePatch(void* state, void* lease);
int __cdecl ConfigurePatching(void* enterPatch, void* leavePatch, void* state);
```

内置 ImGui 面板显示 Host 状态和已加载的 Mod。DX12 需要交换链对应的 DIRECT queue。接入应覆盖交换链创建，或者由合作宿主显式绑定已经创建的交换链与队列。Corehold 启动参数只负责选择图形 API。见 [图形接入](GRAPHICS.md)。

## 软停止与诊断

合作宿主可通过同一类型取得 cdecl 方法 `Shutdown()`、`Resume()`、`GetState()` 和 `GetLastError(buffer, capacity)`。Corehold 自动调用的是 `Entry`，额外的停止和恢复调用由宿主负责。请在 loader lock、图形回调和 Mod 生命周期回调之外调用这些管理方法。

- `Shutdown` 暂停绘制，释放前端资源，停止 Mod 和 Host。CoreCLR 和原生 dispatcher 继续驻留。`Resume` 使用已有参数重新创建 Host 和扫描 Mod。
- WGL 资源由拥有当前 GL context 的渲染线程清理。工作线程发起的停止最多等待 5 秒。超时后保留资源所有权，待渲染线程继续运行再重试 `Shutdown`，成功后再恢复。
- `GetState` 返回 `NotStarted=0`、`Starting=1`、`Running=2`、`Stopping=3`、`Stopped=4` 或 `Faulted=5`。`GetLastError(0, 0)` 返回包含结尾 NUL 的 UTF-8 缓冲区长度，分配后再次调用即可读取。
- 需要支持重载的 Mod 应在宿主或显式共享的契约程序集中定义原生委托及其 ABI 参数类型，使旧的 Mod 加载上下文可被回收。
