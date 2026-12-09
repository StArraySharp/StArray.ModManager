# Attribute-based hooks

[简体中文](../zh/HOOKS.md)

Reference the ModManager SDK and the hook source generator from your Mod project. Adjust these paths for your project.

```xml
<ItemGroup>
  <ProjectReference Include="../../src/StArray.ModManager/StArray.ModManager.csproj" />
  <ProjectReference Include="../../src/StArray.ModManager.Analyzer/StArray.ModManager.Analyzer.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

Annotate static methods in a top-level `partial class` and call `InstallHooks(context)` from `IContextualModPlugin.OnLoad(IModContext context)`. The generator emits a `MethodNameOriginal(...)` helper for each declaration. The Host drains callbacks before invoking the Mod's `OnUnload`. Call `UninstallHooks()` outside the callbacks to retire them early. A failed installation cleans up hooks installed by that call and reports the error.

```csharp
using System.Runtime.InteropServices;
using StArray.ModManager.Hooks;
using StArray.ModManager.Runtime;

internal static partial class AppHooks
{
    [NativeHook("example.dll", "ReadValue", Convention = CallingConvention.Cdecl)]
    private static int ReadValue(int index) => ReadValueOriginal(index);
}

// Call AppHooks.InstallHooks(context) in the Mod's OnLoad(IModContext context).
```

- `NativeHook` accepts a library and export name, a Windows library and RVA, or the name of a static parameterless `nint` resolver. Use an export or a custom resolver on other platforms.
- `UnmanagedHook` accepts an assembly, optional namespace, class, and method. Select an overload with `ParameterCount` or `ParameterTypeNames`. Type names take precedence. Unity Mono and IL2CPP hosts can supply the resolver through `UnityBackendSession`.
- Match the target's ABI, including calling convention, instance pointer and any IL2CPP-specific arguments. Use primitive numeric types and `nint` for pointers where possible. `Enabled = false` skips the declaration during installation.
- Handle exceptions inside the callback before returning to native code. Custom address resolvers must keep the target code valid for the process lifetime, since Seam retains the entry dispatcher and original trampoline.
- The host must provide an `INativeHookFactory` that drains callbacks. Seam also requires the host's patch coordinator to cover the target's native callers during first installation. [Seam integration](SEAM.md) · [Unity backend](UNITY.md)

To migrate legacy declarations, pass `IModContext` to the generated installer and use ordinary static methods with the target ABI for hook callbacks.
