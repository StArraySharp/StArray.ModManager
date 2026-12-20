using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Graphics.Vulkan;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Platforms.Posix;

// Preserve references compiled against the old platform assembly.
[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(EglGraphicsHook))]

namespace StArray.ModManager.Android.Rendering;

/// <summary>Explicit Android graphics adapters; construction does not install any hooks.</summary>
public static class AndroidGraphicsHooks
{
    public static EglGraphicsHook CreateEgl(INativeHookFactory hooks, IGraphicsFrameSink sink,
        Action<Exception>? diagnostic = null) => new(hooks, sink, "libEGL.so", diagnostic);

    public static VulkanGraphicsHook CreateVulkan(INativeHookFactory hooks,
        IVulkanOverlayRenderer? renderer = null, Action<Exception>? diagnostic = null) =>
        new(hooks, renderer, "libvulkan.so", diagnostic);
}
