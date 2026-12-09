# Unity Mono / IL2CPP 后端

`StArray.ModManager.Backend.Unity` 是独立的 `net10.0` 程序集，依赖 Common，为 Mods 提供对目标 Unity 运行时的反射、对象与 GC 句柄、UnityEngine 包装及主线程调度。旧的 Mono、IL2CPP 和 RuntimeAbstractions 命名空间仍可用，引用旧程序集的 Mod 需重新编译。

## 附着运行时

```csharp
using StArray.ModManager.Backend.Unity;
using StArray.ModManager.Hosting;

using var unity = await UnityBackendSession.AttachAsync(new UnityBackendOptions
{
    ReadyTimeout = TimeSpan.FromSeconds(10)
});
await using var host = ModManagerHost.CreateBuilder(appDirectory)
    .AddModDirectory("Mods")
    .UseServices(unity)
    .ShareAssembly(typeof(UnityBackendSession).Assembly)
    .Build();
await host.StartAsync();
// Run the application. Dispose the Host before the Unity session.
```

每进程允许一个活动会话。自动探测从已加载的 `UnityPlayer.dll`、`UnityPlayer.so` 或 `libunity.so` 开始，等待 domain 与 `UnityEngine.Object` 就绪，支持超时和取消。接入或退出只管理后端会话，游戏运行时和 domain 由游戏持有。自定义库名需要同时指定 `UnityBackendOptions.Backend` 和 `RuntimeLibraryPath`，指向已加载且导出所需符号的模块。Native resolver 与目标模块绑定后在进程内固定。等待附着时须让游戏初始化线程继续执行。

会话通过 `IServiceProvider` 暴露 `UnityBackendSession`、`UnityApi`、`IAppDomain` 和 `UnityMainThreadScheduler`。同时使用平台服务时由宿主组合 provider。Android 的 `AndroidHostServices.CreateBuilder(context, applicationServices: unity)` 会组合服务，仍需 `ShareAssembly`。Corehold 可用 `--unity` 启用后端，自动将它接入 Host 并共享程序集。[Android 接入](ANDROID.md) · [Corehold](COREHOLD.md)

## 反射与对象所有权

```csharp
using StArray.ModManager.RuntimeAbstractions;

var api = (UnityApi?)context.Services.GetService(typeof(UnityApi))
    ?? throw new InvalidOperationException("Unity backend is unavailable.");
var player = new RuntimeObject(playerPointer);
var type = api.Assembly("Assembly-CSharp").Class("MyGame", "Player");

int score = type.Method("GetScore").WithParameterCount(0).On(player).InvokeUnbox<int>();
type.Field("Health").On(player).Set(100);

using var name = api.NewStringRooted("potion");
type.Method("AddItem").WithParameterTypes("System.Int32", "System.String").On(player)
    .WithArguments(RuntimeArgument.FromValue(3),
        RuntimeArgument.FromObject(new RuntimeObject(name.Target)))
    .InvokeVoid();
```

实例成员用 `On(...)`，静态成员用 `Static()`。同参数数量的重载用 `WithParameterTypes(...)`。`FromValue` 使用符合目标 ABI 的值布局，`FromObject` 接收目标运行时的对象指针。`InvokeUnbox<T>()` 用于可直接复制布局的值。高层 API 自动附着当前线程，低层 `IAppDomain` 和 `IRuntime*` 操作可用 `RuntimeManager.Attach()` 在同一线程同步执行，附着作用域应在任何 `await` 前结束。

对象、字符串、数组与调用返回的包装默认借用目标指针。需跨调用保留时，用 `api.Root(...)` 或 `NewStringRooted(...)` 持有并释放目标运行时的 `RuntimeGcHandle`。保存裸数据地址还需固定对象。`NewUninitialized()` 只分配存储，构造函数需显式调用。闭合泛型可从 `api.TypeOf(targetObject)` 获取，或用 `MakeGenericType(...)`、`MakeGenericMethod(...)` 传入目标运行时的类型元数据。泛型调用暂不支持 `ref` / `out`，IL2CPP 需要已由 AOT 生成的闭合实例。

## IL2CPP ABI

GC handle 默认使用 `LegacyUInt32`。目标 Unity 6 采用指针宽度句柄时，显式设置 `UnityBackendOptions.Il2CppGcHandleAbi` 为 `Il2CppGcHandleAbi.PointerSized`（命名空间 `StArray.ModManager.Il2Cpp`）。Corehold 对应 `--unity --unity-gchandles pointer`。首次绑定后 ABI 固定。使用 `Il2CppMethod.FunctionPtr` 时，应核对目标 Unity 构建的 `MethodInfo` 布局。

## Unity 主线程

UnityEngine 包装访问实际游戏对象，部分调用要求真实 Unity 主线程。合作宿主在 Update 线程上调用一次 `unity.MainThread.BindCurrentThread()`，随后每帧调用 `unity.MainThread.Pump()`。

```csharp
using StArray.ModManager.UnityEngine;

await unity.MainThread.InvokeAsync(() =>
{
    var player = GameObject.Find("Player");
    if (player?.IsAlive == true && player.Transform is { } transform)
    {
        var position = transform.Position;
        // Use position on the Unity main thread.
    }
});
```

也可以为已确认原生 ABI 的非泛型实例 `void Update()` 安装 `UnityUpdateHook`。它支持 Mono 的 `void(self)` 与 IL2CPP 的 `void(self, MethodInfo*)`，先调用原方法，再处理队列。安装前向 Mod 作用域登记 Hook 所有权，停止时在回调之外停用并排空。图形 Present 和 ImGui Render 由各自渲染线程驱动。[Seam Hook 生命周期](SEAM.md) · [图形接入](GRAPHICS.md)

## 验证

从仓库根目录运行 Unity 相关托管回归。Mono C API 另有独立进程的历史验证，真实 Unity Player 和 Android 设备仍待验收。

```bash
dotnet test tests/StArray.ModManager.Remake.Tests/StArray.ModManager.Remake.Tests.csproj -c Release --filter 'FullyQualifiedName~Unity'
```
