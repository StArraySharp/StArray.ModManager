using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Backend.Common.Native;

public readonly record struct NativeLibraryRequest(string LibraryName, Assembly ImportingAssembly,
    DllImportSearchPath? SearchPath);

public delegate nint NativeLibrarySearchCallback(in NativeLibraryRequest request);

/// <summary>One CLR resolver per assembly, multiple ordered and individually scoped callbacks.</summary>
public static class NativeLibraryResolver
{
    private static readonly ConditionalWeakTable<Assembly, ResolverState> States = new();
    private static readonly object InstallGate = new();
    [ThreadStatic] private static HashSet<(Assembly, string)>? _requests;
    [ThreadStatic] private static HashSet<Registration>? _executing;

    public static void Install(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (InstallGate)
        {
            if (States.TryGetValue(assembly, out _)) return;
            // Publish only after CLR installation succeeds; a foreign resolver is an error.
            var state = new ResolverState();
            NativeLibrary.SetDllImportResolver(assembly, Resolve);
            States.Add(assembly, state);
        }
    }

    public static void Install<T>() => Install(typeof(T).Assembly);

    public static IDisposable Register(Assembly assembly, NativeLibrarySearchCallback callback,
        int priority = 0, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Install(assembly);
        var state = States.GetValue(assembly, _ => throw new InvalidOperationException());
        lock (state.Gate)
        {
            var registration = new Registration(state, callback, priority, state.Sequence++, onError);
            state.Registrations.Add(registration);
            return registration;
        }
    }

    internal static nint Resolve(string name, Assembly assembly, DllImportSearchPath? flags)
    {
        if (!States.TryGetValue(assembly, out var state)) return 0;
        var requests = _requests ??= [];
        if (!requests.Add((assembly, name))) return 0;
        try
        {
            Registration[] snapshot;
            lock (state.Gate)
                snapshot = state.Registrations.OrderByDescending(r => r.Priority).ThenBy(r => r.Sequence).ToArray();
            var request = new NativeLibraryRequest(name, assembly, flags);
            foreach (var registration in snapshot)
            {
                var handle = registration.Invoke(in request);
                if (handle != 0) return handle;
            }
            return 0;
        }
        finally { requests.Remove((assembly, name)); }
    }

    private sealed class ResolverState
    {
        internal readonly object Gate = new();
        internal readonly List<Registration> Registrations = [];
        internal long Sequence;
    }

    private sealed class Registration(ResolverState state, NativeLibrarySearchCallback callback,
        int priority, long sequence, Action<Exception>? onError) : IDisposable, IQuiescentResource
    {
        private NativeLibrarySearchCallback? _callback = callback;
        private Action<Exception>? _onError = onError;
        private readonly object _gate = new();
        private int _inFlight;
        internal int Priority => priority;
        internal long Sequence => sequence;

        internal nint Invoke(in NativeLibraryRequest request)
        {
            NativeLibrarySearchCallback current;
            lock (_gate)
            {
                if (_callback is null) return 0;
                current = _callback;
                _inFlight++;
            }
            var executing = _executing ??= [];
            var wasAdded = executing.Add(this);
            try { return current(in request); }
            catch (Exception error)
            {
                try { _onError?.Invoke(error); } catch { /* Diagnostics cannot break resolution. */ }
                return 0;
            }
            finally
            {
                if (wasAdded) executing.Remove(this);
                lock (_gate) { _inFlight--; Monitor.PulseAll(_gate); }
            }
        }

        public void Dispose()
        {
            lock (state.Gate) state.Registrations.Remove(this);
            lock (_gate)
            {
                _callback = null;
                _onError = null;
                // Self-disposal cannot wait for its own stack; all other disposal drains callbacks.
                if (_executing?.Contains(this) != true)
                    while (_inFlight != 0) Monitor.Wait(_gate);
            }
        }

        public void Quiesce()
        {
            if (_executing?.Contains(this) == true)
                throw new InvalidOperationException("Drain resolver callbacks outside their own callback.");
            Dispose();
        }
    }
}
