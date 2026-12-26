using System;
using StArray.ModManager.Runtime;
using Packet = (int Device, int Phase, int DeviceId, int Pointer, float X, float Y,
    float Dx, float Dy, int Fingers, int Buttons, int Button, int Key, int Repeat,
    float WheelX, float WheelY, float Pressure, long Time, int Width, int Height, int Modifiers);

namespace StArray.ModManager.Input;

public enum InputDevice { Window, Finger, Mouse, Keyboard, Pen }
public enum InputPhase { Reset, Down, Move, Up, Cancel, Hover, Scroll, ButtonDown, ButtonUp, Click }

public readonly record struct GameInputEvent(InputDevice Device, InputPhase Phase, int DeviceId,
    int PointerId, float X, float Y, float DeltaX, float DeltaY, int FingerCount, int Buttons,
    int Button, int KeyCode, int RepeatCount, float WheelX, float WheelY, float Pressure,
    long TimeMs, int Width, int Height, int Modifiers);

// Only BCL types cross the boundary between collectible Mod load contexts.
public static class GameInput
{
    public const string ProviderId = "starray.input.android";
    internal const string Channel = ProviderId + ".v1";

    public static IDisposable Subscribe(IModContext context, Action<GameInputEvent> callback)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(callback);
        if (AppContext.GetData(Channel) is not Func<Action<Packet>, IDisposable> subscribe)
            throw new InvalidOperationException("Enable " + ProviderId + " and declare it in Dependencies.");
        var subscription = subscribe(p => callback(new GameInputEvent((InputDevice)p.Device, (InputPhase)p.Phase,
            p.DeviceId, p.Pointer, p.X, p.Y, p.Dx, p.Dy, p.Fingers, p.Buttons, p.Button, p.Key, p.Repeat,
            p.WheelX, p.WheelY, p.Pressure, p.Time, p.Width, p.Height, p.Modifiers)));
        try { return context.Own(subscription); }
        catch { subscription.Dispose(); throw; }
    }
}
