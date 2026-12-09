using StArray.ModManager.Backend.Common.Hooks;

namespace StArray.ModManager.Windows.Rendering;

internal sealed class HookLifetime
{
    private readonly object _gate = new();
    private readonly object _stopGate = new();
    private readonly List<(Action Enable, Action Disable, IDisposable Handle)> _hooks = [];
    private readonly Dictionary<nint, object> _targets = [];
    private bool _stopping;
    private bool _stopped;
    private bool _enabled;
    private int _callbacks;
    [ThreadStatic] private static HashSet<HookLifetime>? s_entered;

    internal INativeHook<T> Add<T>(INativeHookFactory factory, nint target, T detour) where T : Delegate
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_targets.TryGetValue(target, out var existing))
                return existing as INativeHook<T> ?? throw new InvalidOperationException("A target has incompatible hook signatures.");
            var hook = factory.Create(target, detour);
            _targets.Add(target, hook);
            _hooks.Add((hook.Enable, hook.Disable, hook));
            return hook;
        }
    }

    internal void Enable()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            foreach (var hook in _hooks) hook.Enable();
            // A partially installed driver must only forward native calls. In particular, do
            // not create GL resources/retain DX queues until every initial hook is enabled.
            _enabled = true;
        }
    }

    // Tracks the entire reverse P/Invoke, including its call to the original native function.
    internal bool Enter(out bool render)
    {
        lock (_gate)
        {
            _callbacks++;
            var entered = s_entered ??= [];
            render = _enabled && !_stopping && entered.Add(this);
            return render;
        }
    }

    internal void Exit(bool render)
    {
        lock (_gate)
        {
            if (render) s_entered!.Remove(this);
            if (--_callbacks == 0) Monitor.PulseAll(_gate);
        }
    }

    internal void StopAndDrain()
    {
        if (s_entered?.Contains(this) == true)
            throw new InvalidOperationException("Stop the graphics hook outside its render callback.");
        lock (_stopGate)
        {
            lock (_gate)
            {
                if (_stopped) return;
                _stopping = true;
                _enabled = false;
            }
            // Do not hold _gate while changing routing or waiting for callbacks.
            List<Exception> failures = [];
            foreach (var hook in _hooks)
                try { hook.Disable(); } catch (Exception error) { failures.Add(error); }
            lock (_gate)
                while (_callbacks != 0) Monitor.Wait(_gate);
            if (failures.Count != 0) throw new AggregateException("Some hooks could not be disabled. Stop can be retried.", failures);
            foreach (var hook in _hooks.AsEnumerable().Reverse())
                try { hook.Handle.Dispose(); } catch (Exception error) { failures.Add(error); }
            if (failures.Count != 0) throw new AggregateException("Some hook owners could not be released. Stop can be retried.", failures);
            _hooks.Clear();
            _targets.Clear();
            lock (_gate) _stopped = true;
        }
    }
}
