using System.Runtime.InteropServices;
using Android.Opengl;
using ImGui4NET;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.ImGui;
using Gui = ImGui4NET.ImGui;

namespace AndroidEglHook;

internal sealed class EglFrame : IDisposable
{
    private const int EglOpenGlEs3BitKhr = 0x0040;
    private static readonly SeamCooperativeCoordinator Coordinator = new();
    // Seam retains its dispatcher and trampoline for the lifetime of the process.
    private static readonly nint Shim = NativeLibrary.Load("libmodmanager_egl_sample.so");
    private static readonly nint SwapEntry = NativeLibrary.GetExport(Shim, "sample_eglSwapBuffers");
    private static readonly SwapBuffers Swap = Marshal.GetDelegateForFunctionPointer<SwapBuffers>(SwapEntry);
    private readonly EGLDisplay _display;
    private EGLContext? _context;
    private EGLSurface? _surface;
    private GraphicsFrame _frame;
    private ImGuiFrameSink? _sink;
    private INativeHook<SwapBuffers>? _hook;
    private Exception? _renderError;
    private bool _placeWindow = true;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint SwapBuffers(nint display, nint surface);

    [DllImport("libEGL.so", EntryPoint = "eglGetProcAddress")]
    private static extern nint GetGlProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    public EglFrame(global::Android.Views.Surface window, int width, int height, float density,
        IAndroidManager manager)
    {
        _display = EGL14.EglGetDisplay(EGL14.EglDefaultDisplay)!;
        Check(_display.NativeHandle != 0, "eglGetDisplay");
        var version = new int[2];
        Check(EGL14.EglInitialize(_display, version, 0, version, 1), "eglInitialize");

        try
        {
            int[] attributes =
            [
                EGL14.EglSurfaceType, EGL14.EglWindowBit,
                EGL14.EglRenderableType, EglOpenGlEs3BitKhr,
                EGL14.EglRedSize, 8, EGL14.EglGreenSize, 8, EGL14.EglBlueSize, 8,
                EGL14.EglNone
            ];
            var configs = new EGLConfig[1];
            var count = new int[1];
            Check(EGL14.EglChooseConfig(_display, attributes, 0, configs, 0, 1, count, 0) && count[0] > 0,
                "eglChooseConfig");
            _context = EGL14.EglCreateContext(_display, configs[0], EGL14.EglNoContext,
                [EGL14.EglContextClientVersion, 3, EGL14.EglNone], 0);
            Check(_context!.NativeHandle != 0, "eglCreateContext");
            _surface = EGL14.EglCreateWindowSurface(_display, configs[0], window, [EGL14.EglNone], 0);
            Check(_surface!.NativeHandle != 0, "eglCreateWindowSurface");
            _frame = new GraphicsFrame(new GraphicsSurface(GraphicsApi.OpenGLES, (nint)_surface.NativeHandle),
                (nint)_display.NativeHandle, (nint)_context.NativeHandle, 0, 0, width, height, 1);
            _sink = CreateSink(density, manager.CreatePanel(density));
            _hook = new SeamNativeHookFactory(Coordinator).Create<SwapBuffers>(SwapEntry, RenderAndSwap);
            _hook.Enable();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private ImGuiFrameSink CreateSink(float density, IAndroidManagerPanel panel) => new(new ImGuiFrontendOptions
    {
        GetGlProcAddress = (_, name) => GetGlProcAddress(name),
        Draw = current =>
        {
            if (_placeWindow)
            {
                const int margin = 10;
                panel.InitializeStyle();
                Gui.SetNextWindowPos(new ImVec2 { x = margin * density, y = margin * density }, default, default);
                Gui.SetNextWindowSize(new ImVec2
                {
                    x = Math.Max(1, current.Width - 2 * margin * density),
                    y = Math.Max(1, current.Height - 2 * margin * density)
                }, default);
                _placeWindow = false;
            }
            panel.Draw();
        }
    });

    private uint RenderAndSwap(nint display, nint surface)
    {
        try { _sink!.Render(_frame); }
        catch (Exception error) { _renderError = error; }
        return _hook!.Original(display, surface);
    }

    public void Draw()
    {
        MakeCurrent();
        try
        {
            GLES20.GlClearColor(0.08f, 0.16f, 0.28f, 1);
            GLES20.GlClear(GLES20.GlColorBufferBit);
            using (Coordinator.EnterExecution())
                Check(Swap(_frame.Device, _frame.Surface.Handle) != 0, "eglSwapBuffers");
            if (_renderError is { } error)
                throw new InvalidOperationException("The swap callback could not render Mod Manager.", error);
        }
        finally
        {
            ClearCurrent();
        }
    }

    // SurfaceView touch coordinates are in view pixels. Scale to the EGL framebuffer.
    public unsafe void Touch(float x, float y, int viewWidth, int viewHeight, bool? pressed)
    {
        if (viewWidth <= 0 || viewHeight <= 0) return;
        _sink!.SendInput(_frame.Surface, io =>
        {
            ImGuiIO.AddMouseSourceEvent(io, ImGuiMouseSource.ImGuiMouseSource_TouchScreen);
            ImGuiIO.AddMousePosEvent(io, x * _frame.Width / viewWidth, y * _frame.Height / viewHeight);
            if (pressed is { } down) ImGuiIO.AddMouseButtonEvent(io, 0, down ? (byte)1 : (byte)0);
        });
    }

    private void MakeCurrent() =>
        Check(EGL14.EglMakeCurrent(_display, _surface, _surface, _context), "eglMakeCurrent");

    private void ClearCurrent() =>
        EGL14.EglMakeCurrent(_display, EGL14.EglNoSurface, EGL14.EglNoSurface, EGL14.EglNoContext);

    public void Dispose()
    {
        _hook?.Dispose();
        try
        {
            // Before the first frame there is no ImGui session to release.
            if (_sink is not null)
            {
                MakeCurrent();
                _sink.Release(_frame.Surface);
                _sink.Dispose();
            }
        }
        finally
        {
            ClearCurrent();
            if (_surface is { NativeHandle: not 0 }) EGL14.EglDestroySurface(_display, _surface);
            if (_context is { NativeHandle: not 0 }) EGL14.EglDestroyContext(_display, _context);
            EGL14.EglTerminate(_display);
            EGL14.EglReleaseThread();
        }
    }

    private static void Check(bool success, string operation)
    {
        if (!success) throw new InvalidOperationException($"{operation} failed (0x{EGL14.EglGetError():x}).");
    }
}
