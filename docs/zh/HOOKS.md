# 声明式 Hook

[English](../en/HOOKS.md)

在 Mod 项目中引用 ModManager SDK，并引用 Hook 源生成器。按项目位置调整路径。

```xml
<ItemGroup>
  <ProjectReference Include="../../src/StArray.ModManager/StArray.ModManager.csproj" />
  <ProjectReference Include="../../src/StArray.ModManager.Analyzer/StArray.ModManager.Analyzer.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

在顶层 `partial class` 中给静态方法添加特性，并从 `IContextualModPlugin.OnLoad(IModContext context)` 调用 `InstallHooks(context)`。生成器为每个方法生成 `方法名Original(...)`。宿主停止时先排空回调，再调用 Mod 的 `OnUnload`。也可在回调外调用 `UninstallHooks()` 提前卸载。安装失败会清理已安装的 Hook，并向调用方报告错误。

```csharp
using System.Runtime.InteropServices;
using StArray.ModManager.Hooks;
using StArray.ModManager.Runtime;

internal static partial class AppHooks
{
    [NativeHook("example.dll", "ReadValue", Convention = CallingConvention.Cdecl)]
    private static int ReadValue(int index) => ReadValueOriginal(index);
}

// 在 Mod 的 OnLoad(IModContext context) 中调用 AppHooks.InstallHooks(context)。
```

- `NativeHook` 接受库名与导出符号、Windows 库名与 RVA，或由 `nameof` 指定的静态无参 `nint` 地址解析方法。非 Windows 上可用导出符号或自定义解析方法。
- `UnmanagedHook` 接受程序集、可选命名空间、类名和方法名。用 `ParameterCount` 或 `ParameterTypeNames` 区分重载，后者优先。接入 Unity Mono 或 IL2CPP 的宿主通过 `UnityBackendSession` 提供解析服务。
- 委托参数和返回值要匹配实际 ABI，包括调用约定、实例指针或 IL2CPP 的附加参数。推荐用基础数值类型和 `nint` 表示指针。`Enabled = false` 会在安装时跳过该声明。
- 在回调内处理异常，避免异常穿过原生调用边界。自定义地址解析方法应保证目标代码在进程期间有效，因为 Seam 会保留入口跳转和原函数 trampoline。
- 宿主需要提供支持回调排空的 `INativeHookFactory`。Seam 首次安装还需要宿主提供覆盖目标调用线程的协调器。[Seam 接入](SEAM.md) · [Unity 后端](UNITY.md)

旧版声明可以按上面的方式迁移。生成的安装方法需要传入 `IModContext`，Hook 回调使用带正确 ABI 的普通静态方法。
