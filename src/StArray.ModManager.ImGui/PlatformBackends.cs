using System.Runtime.InteropServices;
using ImGui4NET.Backend.Android;
using ImGui4NET.Backend.Win32;
using StArray.ModManager.Backend.Common.Graphics;

namespace StArray.ModManager.ImGui;

/// <summary>Adapters for the official ImGui4NET platform backends. Inputs still belong to the host.</summary>
public static unsafe class ImGuiPlatformBackends
{
    public static IImGuiPlatformBackend Win32(nint window, bool openGl = false) => new Win32Backend(window, openGl);

    /// <summary>
    /// Takes an extra ANativeWindow reference and releases it at shutdown. Pass a real ANativeWindow*,
    /// not a jobject, Surface, EGLSurface or EGLContext. The host forwards AInputEvent while valid.
    /// </summary>
    public static IImGuiPlatformBackend Android(nint nativeWindow) => new AndroidBackend(nativeWindow);

    /// <summary>Call from sink.SendInput so the correct context and synchronization are in effect.</summary>
    public static int HandleAndroidInputEvent(nint inputEvent)
    {
        if (inputEvent == 0) throw new ArgumentNullException(nameof(inputEvent));
        return ImGui_ImplAndroid.HandleInputEvent((AInputEvent*)inputEvent);
    }

    /// <summary>
    /// Call from sink.SendInput under the selected ImGui context. The pinned 1.93.1 native Win32
    /// package exports this function, although its generated managed bindings omit the declaration.
    /// Returning a value here does not decide whether the host should consume the original message.
    /// </summary>
    public static nint HandleWin32Message(nint window, uint message, nuint wParam, nint lParam)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return Win32WndProcHandler(window, message, wParam, lParam);
    }

    private sealed class Win32Backend(nint window, bool openGl) : IImGuiPlatformBackend
    {
        private bool _initialized;
        public void Initialize()
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            if (window == 0) throw new ArgumentNullException(nameof(window));
            if ((openGl ? ImGui_ImplWin32.InitForOpenGL((void*)window) : ImGui_ImplWin32.Init((void*)window)) == 0)
                throw new InvalidOperationException("ImGui Win32 backend initialization failed.");
            _initialized = true;
        }
        public void NewFrame(in GraphicsFrame frame) => ImGui_ImplWin32.NewFrame();
        public void Dispose()
        {
            if (!_initialized) return;
            ImGui_ImplWin32.Shutdown();
            _initialized = false;
        }
    }

    private sealed class AndroidBackend(nint nativeWindow) : IImGuiPlatformBackend
    {
        private bool _initialized;
        public void Initialize()
        {
            if (!OperatingSystem.IsAndroid()) throw new PlatformNotSupportedException();
            if (nativeWindow == 0) throw new ArgumentNullException(nameof(nativeWindow));
            ANativeWindow_acquire(nativeWindow);
            try
            {
                if (ImGui_ImplAndroid.Init((ANativeWindow*)nativeWindow) == 0)
                    throw new InvalidOperationException("ImGui Android backend initialization failed.");
                _initialized = true;
            }
            catch { ANativeWindow_release(nativeWindow); throw; }
        }
        public void NewFrame(in GraphicsFrame frame) => ImGui_ImplAndroid.NewFrame();
        public void Dispose()
        {
            if (!_initialized) return;
            ImGui_ImplAndroid.Shutdown();
            ANativeWindow_release(nativeWindow);
            _initialized = false;
        }
    }

    [DllImport("android", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ANativeWindow_acquire(nint window);
    [DllImport("android", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ANativeWindow_release(nint window);

    [DllImport("imgui_backend_win32", CallingConvention = CallingConvention.Cdecl,
        EntryPoint = "_Z30ImGui_ImplWin32_WndProcHandlerP6HWND__jyx", ExactSpelling = true)]
    private static extern nint Win32WndProcHandler(nint window, uint message, nuint wParam, nint lParam);
}
