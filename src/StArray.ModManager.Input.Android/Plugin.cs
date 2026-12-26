using Android.App;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using StArray.ModManager.Android.Interop;
using StArray.ModManager.Runtime;
using StArray.ModManager.Input;

[assembly: ModEntryPoint(typeof(InputPlugin))]
[assembly: System.Reflection.AssemblyMetadata("StArray.ModManager.Platform", "android")]

namespace StArray.ModManager.Input;

public sealed class InputPlugin : IModPlugin
{
    public string Id => GameInput.ProviderId;
    public string Name => "Unity Window Input";
    public string Version => "1.0.0";
    public string Author => "StArray";
    public string Description => "Broadcasts foreground Unity window input to subscribed Mods.";
    public IReadOnlyList<string> Dependencies => [];
    private IDisposable? _session;

    public void OnLoad()
    {
        if (!OperatingSystem.IsAndroid()) return;
        var session = new AndroidInputSession();
        _session = session;
        session.Start();
    }

    public void OnUnload() => Interlocked.Exchange(ref _session, null)?.Dispose();
}

internal sealed class AndroidInputSession : IDisposable
{
    private readonly InputBus _bus = new(Report);
    private Handler? _ui;
    private Handler? _handler;
    private Java.Lang.IRunnable? _remove;
    private PointerTracker _tracker = null!;
    private volatile bool _stopped;

    private static void Report(Exception error) => Log.Warn("SMM.Input", error.ToString());

    public void Start()
    {
        using var stream = typeof(InputPlugin).Assembly.GetManifestResourceStream("WindowInput.dex")
            ?? throw new InvalidDataException("Missing window adapter");
        byte[] dex = new byte[stream.Length];
        stream.ReadExactly(dex);
        using var loader = AndroidModDex.Load(dex);
        using var entry = loader.LoadClass("dev.starray.input.WindowInput")!;
        using var appType = Java.Lang.Class.FromType(typeof(Application));
        using var handlerType = Java.Lang.Class.FromType(typeof(Handler));
        var install = entry.GetMethod("install", [appType, handlerType])!;
        var app = Application.Context;
        _tracker = new PointerTracker(ViewConfiguration.Get(app)!.ScaledTouchSlop, _bus.Publish);
        _bus.Start();
        _ui = new Handler(Looper.MainLooper!);
        if (!_ui.Post(() =>
        {
            using (install)
            {
                if (_stopped) return;
                try
                {
                    _handler = new Handler(Receive);
                    _remove = install.Invoke(null, [app, _handler])!.JavaCast<Java.Lang.IRunnable>();
                }
                catch (Exception error) { Report(error); }
            }
        })) throw new InvalidOperationException("Android UI thread unavailable.");
    }

    public void Dispose()
    {
        _stopped = true;
        _bus.Dispose();
        _ui?.Post(() =>
        {
            try { _remove?.Run(); }
            catch (Exception error) { Report(error); }
            finally { _remove?.Dispose(); _handler?.Dispose(); _ui.Dispose(); }
        });
    }

    private void Receive(Message message)
    {
        if (_stopped) return;
        try
        {
            var frame = default(GameInputEvent) with { Width = message.Arg1, Height = message.Arg2, PointerId = -1 };
            switch (message.Obj)
            {
                case null:
                    _tracker.Process(frame with { TimeMs = SystemClock.UptimeMillis() });
                    break;
                case KeyEvent key when key.Action is KeyEventActions.Down or KeyEventActions.Up:
                    _tracker.Process(frame with { Device = InputDevice.Keyboard, DeviceId = key.DeviceId,
                        Phase = key.Action == KeyEventActions.Down ? InputPhase.Down : InputPhase.Up,
                        KeyCode = (int)key.KeyCode, RepeatCount = key.RepeatCount, TimeMs = key.EventTime,
                        Modifiers = (int)key.MetaState });
                    break;
                case MotionEvent motion when ((int)motion.Source & 2) != 0:
                    Motion(frame, motion);
                    break;
            }
        }
        catch (Exception error) { Report(error); }
    }

    private void Motion(GameInputEvent frame, MotionEvent m)
    {
        var phase = m.ActionMasked switch
        {
            MotionEventActions.Down or MotionEventActions.PointerDown => InputPhase.Down,
            MotionEventActions.Up or MotionEventActions.PointerUp => InputPhase.Up,
            MotionEventActions.Move => InputPhase.Move,
            MotionEventActions.Cancel or MotionEventActions.HoverExit => InputPhase.Cancel,
            MotionEventActions.HoverMove or MotionEventActions.HoverEnter => InputPhase.Hover,
            MotionEventActions.Scroll => InputPhase.Scroll,
            MotionEventActions.ButtonPress => InputPhase.ButtonDown,
            MotionEventActions.ButtonRelease => InputPhase.ButtonUp,
            _ => InputPhase.Reset
        };
        if (phase == InputPhase.Reset) return;
        for (int i = 0; i < m.PointerCount; ++i)
        {
            if (phase is not (InputPhase.Move or InputPhase.Cancel) && i != m.ActionIndex) continue;
            var device = m.GetToolType(i) switch
            {
                MotionEventToolType.Mouse => InputDevice.Mouse,
                MotionEventToolType.Stylus or MotionEventToolType.Eraser => InputDevice.Pen,
                _ => InputDevice.Finger
            };
            _tracker.Process(frame with { Device = device, Phase = phase, DeviceId = m.DeviceId,
                PointerId = m.GetPointerId(i), X = m.GetX(i), Y = m.GetY(i), Pressure = m.GetPressure(i),
                Buttons = (int)m.ButtonState, Button = (int)m.ActionButton, TimeMs = m.EventTime,
                WheelX = m.GetAxisValue(Axis.Hscroll), WheelY = m.GetAxisValue(Axis.Vscroll),
                Modifiers = (int)m.MetaState });
        }
    }
}
