namespace StArray.ModManager.Backend.Common.Graphics;

public enum GraphicsApi { OpenGL, OpenGLES, Direct3D11, Direct3D12, Vulkan }

public readonly record struct GraphicsSurface(GraphicsApi Api, nint Handle);

/// <summary>
/// Borrowed native pointers valid only during Render. Sizes are framebuffer pixels.
/// DXGI: Surface.Handle and RenderTarget are the swapchain, Context is the D3D11 immediate
/// context (zero for D3D12), CommandQueue is the swapchain's D3D12 direct queue.
/// GL: Context is the current GL/EGL context, RenderTarget is the default framebuffer (zero).
/// WGL uses Surface.Handle = HGLRC, Device = HDC; EGL uses Surface.Handle = EGLSurface,
/// Device = EGLDisplay; GLX uses Surface.Handle = drawable, Device = Display*.
/// Vulkan uses its separate submission contract; a generic callback cannot synchronize it.
/// </summary>
public readonly record struct GraphicsFrame(
    GraphicsSurface Surface, nint Device, nint Context, nint RenderTarget,
    nint CommandQueue, int Width, int Height, long Generation);

/// <summary>
/// Called on the target's rendering thread. Release must retire all overlay references to
/// the old buffers before returning, including waiting for owned GPU work when necessary.
/// Hook drivers serialize Render/Release for a surface. Never retain borrowed COM pointers
/// without acquiring your own references. Throwing must not escape an unmanaged callback.
/// </summary>
public interface IGraphicsFrameSink
{
    void Render(in GraphicsFrame frame);
    void Release(GraphicsSurface surface);
}
