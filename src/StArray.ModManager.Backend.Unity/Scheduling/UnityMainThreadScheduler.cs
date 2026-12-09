using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Backend.Unity.Scheduling;

/// <summary>Cooperative Unity Update pump. Bind/Pump from the target game's real main-thread callback.</summary>
public sealed class UnityMainThreadScheduler : IDisposable, IQuiescentResource
{
    private readonly object _gate = new();
    private readonly Queue<(Action Run, Action Cancel)> _queue = new();
    private int _thread;
    private bool _disposed, _pumping;
    public bool IsMainThread => Volatile.Read(ref _thread) is var thread && thread != 0 && thread == Environment.CurrentManagedThreadId;
    internal bool IsExecutingCurrentThread { get { lock (_gate) return _pumping && IsMainThread; } }
    public void BindCurrentThread()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread != 0 && !IsMainThread) throw new InvalidOperationException("The Unity main thread is already bound.");
            Volatile.Write(ref _thread, Environment.CurrentManagedThreadId);
        }
    }
    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _queue.Enqueue((() =>
            {
                if (cancellationToken.IsCancellationRequested) { completion.TrySetCanceled(cancellationToken); return; }
                try { action(); completion.TrySetResult(); } catch (Exception error) { completion.TrySetException(error); }
            }, () => completion.TrySetCanceled()));
        }
        return completion.Task;
    }
    /// <summary>Executes at most maxItems queued before this frame. Recursive pumping is rejected.</summary>
    public int Pump(int maxItems = 256)
    {
        if (maxItems <= 0) throw new ArgumentOutOfRangeException(nameof(maxItems));
        int count;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsMainThread) throw new InvalidOperationException("Pump must run on the bound Unity main thread.");
            if (_pumping) throw new InvalidOperationException("Recursive Unity pumping is not supported.");
            _pumping = true;
            count = Math.Min(maxItems, _queue.Count);
        }
        int ran = 0;
        try
        {
            for (; ran < count; ran++)
            {
                Action action;
                lock (_gate)
                {
                    if (_disposed || !_queue.TryDequeue(out var item)) break;
                    action = item.Run;
                }
                action();
            }
            return ran;
        }
        finally
        {
            lock (_gate) { _pumping = false; Monitor.PulseAll(_gate); }
        }
    }
    public void Quiesce()
    {
        lock (_gate)
        {
            if (_pumping && IsMainThread) throw new InvalidOperationException("Stop the scheduler outside its own Update callback.");
            _disposed = true;
            while (_queue.TryDequeue(out var pending)) pending.Cancel();
            while (_pumping) Monitor.Wait(_gate);
        }
    }
    public void Dispose() => Quiesce();
}
