using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hooks;
using StArray.ModManager.Runtime;

namespace SampleMod;

public sealed partial class GeneratedHookMod : IContextualModPlugin
{
    public string Id => "sample.hooks";
    public string Name => "Generated hook fixture";
    public string Version => "1.0.0";
    public string Author => "Tests";
    public string Description => "Verifies attribute-based hook installation.";
    public IReadOnlyList<string> Dependencies => [];
    private static nint _nativeTarget;

    public void OnLoad() { }
    public void OnUnload() { }

    public void OnLoad(IModContext context)
    {
        var resolver = (IUnmanagedHookResolver)context.Services.GetService(typeof(IUnmanagedHookResolver))!;
        _nativeTarget = resolver.Resolve("Fixture", "", "Target", "Native", 0, null);
        InstallHooks(context);
    }

    private static nint ResolveNative() => _nativeTarget;

    [NativeHook(nameof(ResolveNative), Convention = CallingConvention.Cdecl)]
    private static unsafe int Native(byte* value) => NativeOriginal(value) + 10;

    [UnmanagedHook("Fixture", "Tests", "Target", "Managed", ParameterCount = 1, ParameterTypeNames = ["System.Int32"])]
    private static unsafe int Managed(byte* value) => ManagedOriginal(value) + 20;

    [NativeHook("missing-library", "missing-symbol", Enabled = false)]
    private static void Disabled() { }
}
