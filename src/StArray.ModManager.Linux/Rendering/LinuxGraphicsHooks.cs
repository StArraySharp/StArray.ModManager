using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Graphics.Vulkan;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Platforms.Posix;

// Preserve references compiled against the old platform assembly.
[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(EglGraphicsHook))]

namespace StArray.ModManager.Linux.Rendering;

/// <summary>Explicit X11/GLX, EGL (including Wayland) and Vulkan graphics adapters.</summary>
public static class LinuxGraphicsHooks
{
    public static GlxGraphicsHook CreateGlx(INativeHookFactory hooks, IGraphicsFrameSink sink,
        Action<Exception>? diagnostic = null) => new(hooks, sink, diagnostic: diagnostic);

    public static EglGraphicsHook CreateEgl(INativeHookFactory hooks, IGraphicsFrameSink sink,
        Action<Exception>? diagnostic = null) => new(hooks, sink, "libEGL.so.1", diagnostic);

    public static VulkanGraphicsHook CreateVulkan(INativeHookFactory hooks,
        IVulkanOverlayRenderer? renderer = null, Action<Exception>? diagnostic = null) =>
        new(hooks, renderer, "libvulkan.so.1", diagnostic);
}
