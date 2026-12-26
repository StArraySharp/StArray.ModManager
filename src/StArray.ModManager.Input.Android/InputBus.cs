using StArray.ModManager.Backend.Common.Lifetimes;
using Packet = (int Device, int Phase, int DeviceId, int Pointer, float X, float Y,
    float Dx, float Dy, int Fingers, int Buttons, int Button, int Key, int Repeat,
    float WheelX, float WheelY, float Pressure, long Time, int Width, int Height, int Modifiers);

namespace StArray.ModManager.Input;

internal sealed class InputBus(Action<Exception> report) : IDisposable
{
    private readonly object _gate = new();
    private volatile Listener[] _listeners = [];
    private Func<Action<Packet>, IDisposable>? _channel;

    public void Start()
    {
        lock (_gate)
        {
            if (AppContext.GetData(GameInput.Channel) != null)
                throw new InvalidOperationException("Input provider already loaded.");
            _channel = Subscribe;
            AppContext.SetData(GameInput.Channel, _channel);
        }
    }

    private IDisposable Subscribe(Action<Packet> callback)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_channel == null, this);
            var listener = new Listener(this, callback);
            _listeners = [.. _listeners, listener];
            return listener;
        }
    }

    internal void Publish(GameInputEvent e)
    {
        Packet packet = ((int)e.Device, (int)e.Phase, e.DeviceId, e.PointerId, e.X, e.Y, e.DeltaX, e.DeltaY,
            e.FingerCount, e.Buttons, e.Button, e.KeyCode, e.RepeatCount, e.WheelX, e.WheelY, e.Pressure,
            e.TimeMs, e.Width, e.Height, e.Modifiers);
        foreach (var listener in _listeners)
        {
            try { listener.Invoke(packet); }
            catch (Exception error) { report(error); }
        }
    }

    public void Dispose()
    {
        Listener[] listeners;
        lock (_gate)
        {
            if (_channel == null) return;
            if (ReferenceEquals(AppContext.GetData(GameInput.Channel), _channel))
                AppContext.SetData(GameInput.Channel, null);
            _channel = null;
            listeners = _listeners;
            _listeners = [];
        }
        foreach (var listener in listeners) listener.Dispose();
    }

    private sealed class Listener(InputBus owner, Action<Packet> callback) : IDisposable, IQuiescentResource
    {
        private readonly object _sync = new();
        private Action<Packet>? _callback = callback;
        public void Invoke(Packet packet)
        {
            lock (_sync) _callback?.Invoke(packet);
        }
        public void Quiesce() => Dispose();
        public void Dispose()
        {
            lock (_sync) _callback = null;
            lock (owner._gate) owner._listeners = Array.FindAll(owner._listeners, item => item != this);
        }
    }
}

internal sealed class PointerTracker(int slop, Action<GameInputEvent> emit)
{
    private readonly Dictionary<(InputDevice, int, int), Contact> _points = new();
    private record struct Contact(float X, float Y, float StartX, float StartY, long Time, bool Tap, int Button);
    private readonly HashSet<(int Device, int Pointer)> _fingers = [];
    public int Fingers => _fingers.Count;

    public void Process(GameInputEvent e)
    {
        if (e.Phase == InputPhase.Reset)
        {
            _points.Clear();
            _fingers.Clear();
        }
        if (e.Device is InputDevice.Window or InputDevice.Keyboard)
        {
            emit(e with { FingerCount = Fingers });
            return;
        }
        var key = (e.Device, e.DeviceId, e.PointerId);
        bool known = _points.TryGetValue(key, out var point);
        if (!known || e.Phase == InputPhase.Down)
        {
            point = new(e.X, e.Y, e.X, e.Y, e.TimeMs, e.Phase == InputPhase.Down, e.Buttons);
            if (e.Device == InputDevice.Finger && e.Phase == InputPhase.Down)
                _fingers.Add((e.DeviceId, e.PointerId));
        }
        float dx = e.X - point.StartX, dy = e.Y - point.StartY;
        point.Tap &= dx * dx + dy * dy <= slop * slop && e.TimeMs - point.Time <= 500;
        if (e.Phase is InputPhase.Up or InputPhase.Cancel)
        {
            _points.Remove(key);
            if (e.Device == InputDevice.Finger) _fingers.Remove((e.DeviceId, e.PointerId));
        }
        else _points[key] = point with { X = e.X, Y = e.Y };
        e = e with { DeltaX = e.X - point.X, DeltaY = e.Y - point.Y, FingerCount = Fingers };
        emit(e);
        if (e.Phase == InputPhase.Up && point.Tap)
            emit(e with { Phase = InputPhase.Click, Button = point.Button, DeltaX = 0, DeltaY = 0 });
    }
}
