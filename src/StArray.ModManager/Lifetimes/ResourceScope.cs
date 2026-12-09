using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Lifetimes;

/// <summary>Thread-safe ownership, released in reverse registration order.</summary>
public sealed class ResourceScope : IDisposable, IQuiescentResource
{
    private readonly object _gate = new();
    private readonly object _cleanupGate = new();
    private List<IDisposable>? _resources = [];
    private bool _closing;

    public T Own<T>(T resource) where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(resource);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing || _resources is null, this);
            _resources.Add(resource);
        }
        return resource;
    }

    /// <summary>Freezes ownership, then drains participating callback resources before owner teardown.</summary>
    public void Quiesce()
    {
        lock (_cleanupGate)
        {
            IDisposable[] resources;
            lock (_gate) { _closing = true; resources = _resources?.ToArray() ?? []; }
            List<Exception> errors = [];
            for (var i = resources.Length - 1; i >= 0; --i)
                if (resources[i] is IQuiescentResource callbackResource)
                    try { callbackResource.Quiesce(); } catch (Exception error) { errors.Add(error); }
            if (errors.Count != 0) throw new AggregateException("Resource callbacks could not be drained.", errors);
        }
    }

    /// <summary>Failed resources remain owned for retry; already released resources are never disposed twice.</summary>
    public void Dispose()
    {
        lock (_cleanupGate)
        {
            Quiesce();
            IDisposable[] resources;
            lock (_gate) resources = _resources?.ToArray() ?? [];
            List<Exception> errors = [];
            for (var i = resources.Length - 1; i >= 0; --i)
            {
                try
                {
                    resources[i].Dispose();
                    lock (_gate)
                    {
                        int index = _resources!.FindLastIndex(item => ReferenceEquals(item, resources[i]));
                        _resources.RemoveAt(index);
                    }
                }
                // Earlier resources may be dependencies of this one (device before renderer).
                // Keep them alive until the failed dependent has retired successfully.
                catch (Exception error) { errors.Add(error); break; }
            }
            lock (_gate) if (_resources?.Count == 0) _resources = null;
            if (errors.Count != 0) throw new AggregateException("Resource cleanup failed; ownership retained for retry.", errors);
        }
    }
}
