using Android.App;
using Android.Graphics;
using Android.OS;
using Android.Views;

namespace StArray.ModManager.Android.Interop;

/// <summary>A borrowed native window, valid until the next Surface notification or disposal.</summary>
public readonly record struct AndroidSurfaceState(nint NativeWindow, int Width, int Height);

/// <summary>Native .NET for Android Activity/SurfaceHolder adapter. All lifecycle operations run on the main thread.</summary>
public sealed class AndroidLifecycleBridge : Java.Lang.Object,
    Application.IActivityLifecycleCallbacks, ISurfaceHolderCallback
{
    private Activity? _activity;
    private Application? _application;
    private ISurfaceHolder? _holder;
    private AndroidNativeWindow? _window;
    private readonly List<AndroidNativeWindow> _pendingWindows = [];
    private Exception? _surfaceError;
    private readonly Action<Activity?> _onActivity;
    private readonly Action<AndroidSurfaceState> _onSurface;
    private readonly Action<Exception>? _diagnostic;
    private bool _disposed;

    public AndroidLifecycleBridge(Activity activity, Action<Activity?> onActivity,
        Action<AndroidSurfaceState> onSurface, Action<Exception>? diagnostic = null)
    {
        EnsureMainThread();
        ArgumentNullException.ThrowIfNull(activity);
        _onActivity = onActivity ?? throw new ArgumentNullException(nameof(onActivity));
        _onSurface = onSurface ?? throw new ArgumentNullException(nameof(onSurface));
        _diagnostic = diagnostic;
        _activity = activity;
        _application = activity.Application ?? throw new InvalidOperationException("Activity has no Application.");
        _application.RegisterActivityLifecycleCallbacks(this);
        NotifyActivity(activity);
    }

    /// <summary>Observe the application's existing SurfaceView holder. Null detaches and releases its native window.</summary>
    public void ObserveSurface(ISurfaceHolder? holder)
    {
        EnsureMainThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_holder, holder)) { PublishSurface(holder?.Surface); return; }
        _holder?.RemoveCallback(this);
        _holder = holder;
        PublishSurface(null);
        if (holder is null) return;
        holder.AddCallback(this);
        if (holder.Surface is { IsValid: true } surface) PublishSurface(surface);
    }

    public void SurfaceCreated(ISurfaceHolder holder) => PublishSurface(holder.Surface);
    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height) => PublishSurface(holder.Surface);
    public void SurfaceDestroyed(ISurfaceHolder holder) => PublishSurface(null);

    private bool PublishSurface(Surface? surface)
    {
        EnsureMainThread();
        if (_disposed) return true;
        AndroidNativeWindow? next = null;
        try
        {
            if (surface is { IsValid: true }) next = AndroidNativeWindow.FromSurface(surface);
            var state = next is null ? default : new AndroidSurfaceState(next.DangerousGetHandle(), next.Width, next.Height);
            // Notify before releasing the old window, allowing consumers to retire its renderer.
            _onSurface(state);
            _window?.Dispose();
            _window = next;
            foreach (var pending in _pendingWindows) pending.Dispose();
            _pendingWindows.Clear();
            _surfaceError = null;
            return true;
        }
        catch (Exception error)
        {
            // A callback can fail after touching either renderer. Retain both native references
            // until a later notification successfully retires them; never lose cleanup ownership.
            if (next is not null) _pendingWindows.Add(next);
            _surfaceError = error;
            Report(error);
            return false;
        }
    }

    private void NotifyActivity(Activity? activity)
    { try { _onActivity(activity); } catch (Exception error) { Report(error); } }
    private void Report(Exception error)
    { try { _diagnostic?.Invoke(error); } catch { } }

    public void OnActivityCreated(Activity activity, Bundle? savedInstanceState) { }
    public void OnActivityStarted(Activity activity) { }
    public void OnActivityResumed(Activity activity) { if (activity == _activity) NotifyActivity(activity); }
    public void OnActivityPaused(Activity activity) { if (activity == _activity) NotifyActivity(null); }
    public void OnActivityStopped(Activity activity) { }
    public void OnActivitySaveInstanceState(Activity activity, Bundle outState) { }
    public void OnActivityDestroyed(Activity activity)
    {
        if (activity != _activity) return;
        try { Dispose(); } catch (Exception error) { Report(error); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            EnsureMainThread();
            _holder?.RemoveCallback(this);
            _holder = null;
            if (!PublishSurface(null))
                throw new InvalidOperationException("Surface retirement failed; native window references remain owned. Retry Dispose after renderer cleanup.", _surfaceError);
            NotifyActivity(null);
            _application?.UnregisterActivityLifecycleCallbacks(this);
            _application = null;
            _activity = null;
            _disposed = true;
        }
        base.Dispose(disposing);
    }

    private static void EnsureMainThread()
    {
        if (Looper.MyLooper()?.Handle != Looper.MainLooper?.Handle)
            throw new InvalidOperationException("Android lifecycle operations must run on the Android main thread.");
    }
}
