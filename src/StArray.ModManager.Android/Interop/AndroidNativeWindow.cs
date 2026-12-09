using System.Runtime.InteropServices;
using Android.Views;
using Java.Interop;
using Microsoft.Win32.SafeHandles;

namespace StArray.ModManager.Android.Interop;

/// <summary>One owned ANativeWindow reference. A Java Surface handle is not an ANativeWindow pointer.</summary>
public sealed class AndroidNativeWindow : SafeHandleZeroOrMinusOneIsInvalid
{
    private AndroidNativeWindow(nint value) : base(ownsHandle: true) => SetHandle(value);

    public static AndroidNativeWindow FromSurface(Surface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ObjectDisposedException.ThrowIf(!surface.IsValid, surface);
        nint window = ANativeWindow_fromSurface(JniEnvironment.EnvironmentPointer, surface.PeerReference.Handle);
        GC.KeepAlive(surface);
        if (window == 0) throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");
        return new AndroidNativeWindow(window);
    }

    /// <summary>Acquire a separate reference to a valid borrowed window before retaining it.</summary>
    public static AndroidNativeWindow Acquire(nint window)
    {
        if (window == 0) throw new ArgumentOutOfRangeException(nameof(window));
        ANativeWindow_acquire(window);
        return new AndroidNativeWindow(window);
    }

    public int Width => ReadDimension(ANativeWindow_getWidth);
    public int Height => ReadDimension(ANativeWindow_getHeight);
    private int ReadDimension(Func<nint, int> read)
    {
        bool lease = false;
        try { DangerousAddRef(ref lease); return read(handle); }
        finally { if (lease) DangerousRelease(); }
    }
    protected override bool ReleaseHandle() { ANativeWindow_release(handle); return true; }

    [DllImport("android", CallingConvention = CallingConvention.Cdecl)] private static extern nint ANativeWindow_fromSurface(nint environment, nint surface);
    [DllImport("android", CallingConvention = CallingConvention.Cdecl)] private static extern void ANativeWindow_acquire(nint window);
    [DllImport("android", CallingConvention = CallingConvention.Cdecl)] private static extern void ANativeWindow_release(nint window);
    [DllImport("android", CallingConvention = CallingConvention.Cdecl)] private static extern int ANativeWindow_getWidth(nint window);
    [DllImport("android", CallingConvention = CallingConvention.Cdecl)] private static extern int ANativeWindow_getHeight(nint window);
}
