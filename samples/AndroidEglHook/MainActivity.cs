using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using StArray.ModManager.Android.Hosting;
using Uri = Android.Net.Uri;

namespace AndroidEglHook;

[Activity(Name = "com.starray.modmanager.eglhook.MainActivity", MainLauncher = true, Exported = true,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback, Choreographer.IFrameCallback, View.IOnTouchListener
{
    internal const string LogTag = "ModManagerEglSample";
    private const int ImportRequest = 10;
    private static readonly SemaphoreSlim ActivityOwner = new(1, 1);
    private readonly TaskCompletionSource _destroyed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TextView _status = null!;
    private IAndroidManager? _manager;
    private AndroidManagerPaths _paths = null!;
    private TaskCompletionSource<Uri?>? _filePicker;
    private EglFrame? _frame;
    private ImGuiSurfaceView? _surface;
    private int _pointerId = -1;
    private float _touchX, _touchY;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        _status = new TextView(this) { Text = "Starting ModManager…" };
        var layout = new FrameLayout(this);
        layout.AddView(_status);
        var modControls = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(modControls, new LinearLayout.LayoutParams(-1, -2));
        root.AddView(layout, new LinearLayout.LayoutParams(-1, 0, 1));
        SetContentView(root);
        _ = RunManagerAsync(layout, modControls);
    }

    private async Task RunManagerAsync(FrameLayout layout, LinearLayout modControls)
    {
        await ActivityOwner.WaitAsync();
        try
        {
            if (IsDestroyed) return;

            var files = FilesDir!.AbsolutePath!;
            _paths = new(Path.Combine(files, "mods"), Path.Combine(files, "mod-manager"), Path.Combine(files, "imgui"))
                { UseLegacySelection = true };
            Directory.CreateDirectory(_paths.ModDirectory);
            Directory.CreateDirectory(_paths.StateDirectory);
            Directory.CreateDirectory(_paths.ImGuiDirectory);
            await using var manager = ManagerModule.Create(ApplicationContext!, PickModAsync, new ViewServices(modControls, _paths));
            _manager = manager;
            manager.Initialize();
            _status.Text = "Waiting for EGL surface…";
            var surface = new ImGuiSurfaceView(this, text => _frame?.CommitText(text),
                (key, count) => _frame?.PressImeKey(key, count));
            _surface = surface;
            surface.Holder!.AddCallback(this);
            surface.SetOnTouchListener(this);
            layout.AddView(surface, 0, new FrameLayout.LayoutParams(-1, -1));
            surface.RequestFocus();
            await _destroyed.Task;
        }
        catch (Exception error)
        {
            Report(error);
        }
        finally { ActivityOwner.Release(); }
    }

    private sealed class ViewServices(LinearLayout modControls, AndroidManagerPaths paths) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(AndroidManagerPaths) ? paths :
            serviceType == typeof(LinearLayout) ? modControls : null;
    }

    private Task<Uri?> PickModAsync()
    {
        var picker = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        StartActivityForResult(intent, ImportRequest);
        _filePicker = picker;
        return picker.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ImportRequest) return;
        var picker = _filePicker;
        _filePicker = null;
        picker?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
    }

    protected override void OnDestroy()
    {
        StopDrawing();
        _surface?.Holder?.RemoveCallback(this);
        _surface = null;
        _manager = null;
        _filePicker?.TrySetResult(null);
        _filePicker = null;
        _destroyed.TrySetResult();
        base.OnDestroy();
    }

    public void SurfaceCreated(ISurfaceHolder holder) { }
    public void SurfaceDestroyed(ISurfaceHolder holder) => StopDrawing();

    // Draw and release EGL on the same thread while the SurfaceView is valid.
    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        if (_manager is not { } manager || width < 2 || height < 2) return;
        // The soft keyboard can resize this Surface. Keep the active ImGui editor and its buffer.
        if (_frame is { } existing)
        {
            existing.Resize(width, height);
            return;
        }
        try
        {
            float density = Resources?.DisplayMetrics?.Density ?? 1;
            _frame = new EglFrame(holder.Surface!, width, height, density, manager, _paths.ImGuiDirectory);
            DrawFrame();
            Choreographer.Instance!.PostFrameCallback(this);
            _status.Visibility = ViewStates.Gone;
            Log.Info(LogTag, "EGL Hook presented the Mod Manager window.");
        }
        catch (Exception error)
        {
            StopDrawing();
            Report(error);
        }
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (_frame is null) return;
        try
        {
            DrawFrame();
            Choreographer.Instance!.PostFrameCallback(this);
        }
        catch (Exception error)
        {
            StopDrawing();
            Report(error);
        }
    }

    private void DrawFrame()
    {
        var editor = _frame!.Draw();
        if (_surface is { } view)
            view.SetImeWanted(HasWindowFocus && view.HasFocus && editor.Id != 0,
                editor.Multiline, editor.Password, editor.Id);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus) _surface?.SetImeWanted(false, false);
    }

    public bool OnTouch(View? view, MotionEvent? motion)
    {
        if (view is null || motion is null || _frame is not { } frame) return false;
        if (motion.ActionMasked == MotionEventActions.Down)
        {
            view.RequestFocus();
            _pointerId = motion.GetPointerId(0);
            SendTouch(0, true);
        }
        else if (_pointerId >= 0)
        {
            int index = motion.FindPointerIndex(_pointerId);
            switch (motion.ActionMasked)
            {
                case MotionEventActions.Move when index >= 0:
                    SendTouch(index, null);
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.PointerUp when index == motion.ActionIndex:
                    SendTouch(motion.ActionIndex, false);
                    _pointerId = -1;
                    break;
                case MotionEventActions.Cancel:
                    frame.Touch(_touchX, _touchY, view.Width, view.Height, false);
                    _pointerId = -1;
                    break;
            }
        }
        return true;

        void SendTouch(int index, bool? pressed)
        {
            _touchX = motion.GetX(index);
            _touchY = motion.GetY(index);
            frame.Touch(_touchX, _touchY, view.Width, view.Height, pressed);
        }
    }

    private void StopDrawing()
    {
        _surface?.SetImeWanted(false, false);
        Choreographer.Instance!.RemoveFrameCallback(this);
        _pointerId = -1;
        var frame = _frame;
        _frame = null;
        try { frame?.Dispose(); }
        catch (Exception error) { Report(error); }
    }

    private void Report(Exception error)
    {
        Log.Error(LogTag, error.ToString());
        if (IsDestroyed) return;
        _status.Text = error.Message;
        _status.Visibility = ViewStates.Visible;
    }
}
