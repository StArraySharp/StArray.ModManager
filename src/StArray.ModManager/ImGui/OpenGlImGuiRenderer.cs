using ImGui4NET;
using ImGui4NET.Backend.OpenGL3;
using OpenTK;
using StArray.ModManager.Backend.Common.Graphics;
using GL = OpenTK.Graphics.OpenGL4.GL;
using ES = OpenTK.Graphics.ES30.GL;

namespace StArray.ModManager.ImGui;

internal sealed unsafe class OpenGlImGuiRenderer : IImGuiRenderer
{
    private readonly bool _embedded;
    private bool _initialized;

    public OpenGlImGuiRenderer(in GraphicsFrame frame, ImGuiFrontendOptions options)
    {
        _embedded = frame.Surface.Api == GraphicsApi.OpenGLES;
        var resolver = options.GetGlProcAddress ?? throw new InvalidOperationException(
            "Set GetGlProcAddress to resolve functions from the target's current GL/EGL context.");
        // OpenTK only binds the existing context. It does not create a GLFW window or change APIs.
        var copy = frame;
        var bindings = new Bindings(name => resolver(copy, name));
        if (_embedded) ES.LoadBindings(bindings); else GL.LoadBindings(bindings);
        if (ImGui_ImplOpenGL3.Init(options.GlslVersion ?? (_embedded ? "#version 300 es" : "#version 130")) == 0)
            throw new InvalidOperationException("ImGui OpenGL3 backend initialization failed.");
        _initialized = true;
    }

    public void NewFrame() => ImGui_ImplOpenGL3.NewFrame();

    public void Render(ImDrawData* drawData, in GraphicsFrame frame)
    {
        // Applications may leave an offscreen framebuffer bound when they swap. The official
        // ImGui renderer restores its own GL state, but its caller must select the display target.
        if (_embedded)
        {
            ES.GetInteger(OpenTK.Graphics.ES30.GetPName.DrawFramebufferBinding, out int oldFramebuffer);
            ES.BindFramebuffer(OpenTK.Graphics.ES30.FramebufferTarget.DrawFramebuffer, 0);
            try { ImGui_ImplOpenGL3.RenderDrawData(drawData); }
            finally { ES.BindFramebuffer(OpenTK.Graphics.ES30.FramebufferTarget.DrawFramebuffer, oldFramebuffer); }
        }
        else
        {
            GL.GetInteger(OpenTK.Graphics.OpenGL4.GetPName.DrawFramebufferBinding, out int oldFramebuffer);
            GL.BindFramebuffer(OpenTK.Graphics.OpenGL4.FramebufferTarget.DrawFramebuffer, 0);
            try { ImGui_ImplOpenGL3.RenderDrawData(drawData); }
            finally { GL.BindFramebuffer(OpenTK.Graphics.OpenGL4.FramebufferTarget.DrawFramebuffer, oldFramebuffer); }
        }
    }

    public void Dispose()
    {
        if (!_initialized) return;
        ImGui_ImplOpenGL3.Shutdown();
        _initialized = false;
    }

    private sealed class Bindings(Func<string, nint> resolve) : IBindingsContext
    {
        public nint GetProcAddress(string procName) => resolve(procName);
    }
}
