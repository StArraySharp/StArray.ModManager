using StArray.ModManager.Hosting;

namespace StArray.ModManager.Windows.Bootstrap;

public enum CoreholdResult
{
    Success = 0, InvalidArguments = 1, Busy = 2, StartupFailed = 3,
    ShutdownFailed = 4, NotStarted = 5, UnsupportedPlatform = 6
}

public enum CoreholdState { NotStarted, Starting, Running, Stopping, Stopped, Faulted }

internal interface ICoreholdSession
{
    ModManagerHost? Host { get; }
    void Start();
    void Shutdown();
    void Resume();
}

/// <summary>Nonblocking lifecycle gate: a render/Mod callback must never wait for another shutdown.</summary>
internal sealed class CoreholdController(Func<CoreholdOptions, ICoreholdSession> createSession)
{
    private readonly object _gate = new();
    private ICoreholdSession? _session;
    private int _state;
    private string _lastError = "";
    public CoreholdState State => (CoreholdState)Volatile.Read(ref _state);
    public ModManagerHost? Host => Volatile.Read(ref _session)?.Host;
    public string LastError => Volatile.Read(ref _lastError);

    public int Start(CoreholdOptions options) => Execute(CoreholdResult.StartupFailed, () =>
    {
        // Corehold's own loader should call Entry once. Repeated calls never duplicate resources
        // or silently change the existing deployment; Resume uses the previously parsed options.
        if (State == CoreholdState.Running) return CoreholdResult.Success;
        if (_session is not null) return Fail(CoreholdResult.Busy, "A deployment already exists; use Resume after a successful Shutdown.");
        SetState(CoreholdState.Starting);
        try
        {
            var session = createSession(options);
            Volatile.Write(ref _session, session); // Keep ownership even if initialization partially fails.
            session.Start();
            SetState(CoreholdState.Running);
            return CoreholdResult.Success;
        }
        catch (Exception error)
        {
            if (_session is not null)
            {
                try { _session.Shutdown(); }
                catch (Exception cleanup) { error = new AggregateException("Startup and rollback failed; retry Shutdown.", error, cleanup); }
            }
            SetState(CoreholdState.Faulted);
            return Fail(CoreholdResult.StartupFailed, error.ToString());
        }
    });

    public int Shutdown() => Execute(CoreholdResult.ShutdownFailed, () =>
    {
        if (_session is null)
        {
            SetState(CoreholdState.Stopped);
            return CoreholdResult.Success;
        }
        if (State == CoreholdState.Stopped) return CoreholdResult.Success;
        SetState(CoreholdState.Stopping);
        try { _session.Shutdown(); }
        catch { SetState(CoreholdState.Faulted); throw; }
        SetState(CoreholdState.Stopped);
        return CoreholdResult.Success;
    });

    public int Resume() => Execute(CoreholdResult.StartupFailed, () =>
    {
        if (State == CoreholdState.Running) return CoreholdResult.Success;
        if (_session is null) return Fail(CoreholdResult.NotStarted, "Call Entry successfully before Resume.");
        if (State != CoreholdState.Stopped) return Fail(CoreholdResult.Busy, "Finish Shutdown before attempting Resume.");
        SetState(CoreholdState.Starting);
        try { _session.Resume(); }
        catch (Exception error)
        {
            try { _session.Shutdown(); }
            catch (Exception cleanup) { error = new AggregateException("Resume and rollback failed; retry Shutdown.", error, cleanup); }
            SetState(CoreholdState.Faulted);
            return Fail(CoreholdResult.StartupFailed, error.ToString());
        }
        SetState(CoreholdState.Running);
        return CoreholdResult.Success;
    });

    private int Execute(CoreholdResult failure, Func<CoreholdResult> action)
    {
        // Monitor is reentrant. Explicit transitional-state checks reject lifecycle calls from
        // a Mod's OnLoad/OnUnload on this same thread as well as competing native callers.
        if (!Monitor.TryEnter(_gate)) return (int)CoreholdResult.Busy;
        try
        {
            if (State is CoreholdState.Starting or CoreholdState.Stopping) return (int)CoreholdResult.Busy;
            var result = action();
            if (result == CoreholdResult.Success) Volatile.Write(ref _lastError, "");
            return (int)result;
        }
        catch (Exception error) { return (int)Fail(failure, error.ToString()); }
        finally { Monitor.Exit(_gate); }
    }

    internal int Reject(CoreholdResult result, string error) => (int)Fail(result, error);
    private CoreholdResult Fail(CoreholdResult result, string error)
    { Volatile.Write(ref _lastError, error); CoreholdLog.Debug(error); return result; }
    private void SetState(CoreholdState state) => Volatile.Write(ref _state, (int)state);
}
