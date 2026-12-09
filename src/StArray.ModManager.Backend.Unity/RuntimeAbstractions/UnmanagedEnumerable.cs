using System.Collections;

namespace StArray.ModManager.RuntimeAbstractions;

/// <summary>Target-runtime enumerable. Enumerator owns GC roots and must be disposed (foreach does so).</summary>
public class UnmanagedEnumerable(nint ptr) : IEnumerable<RuntimeObject>
{
    public nint Ptr { get; } = ptr;
    public UnmanagedEnumerable(RuntimeObject obj) : this(obj.Ptr) { }
    public bool IsValid => Ptr != 0;
    public int Count => new RuntimeObject(Ptr).InvokeUnbox<int>("get_Count");
    public Enumerator GetEnumerator() => new(Ptr);
    IEnumerator<RuntimeObject> IEnumerable<RuntimeObject>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public RuntimeObject?[] ToArray() => this.Select(value => value.IsValid ? (RuntimeObject?)value : null).ToArray();
    public static implicit operator UnmanagedEnumerable(nint ptr) => new(ptr);
    public static implicit operator UnmanagedEnumerable(RuntimeObject obj) => new(obj);
    public static implicit operator nint(UnmanagedEnumerable value) => value.Ptr;

    public sealed class Enumerator : IEnumerator<RuntimeObject>
    {
        private readonly RuntimeGcHandle _collection;
        private RuntimeGcHandle? _enumerator, _current;
        private bool _disposed, _hasCurrent;
        internal Enumerator(nint collection) => _collection = new(collection, pinned: true);
        public RuntimeObject Current => !_hasCurrent ? throw new InvalidOperationException("Enumeration has no current item.") : new(_current?.Target ?? 0);
        object IEnumerator.Current => Current;
        public bool MoveNext()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var attachment = RuntimeManager.Attach();
            if (_enumerator is null)
            {
                nint value = new RuntimeObject(_collection.Target).Invoke("GetEnumerator");
                _enumerator = new(value, pinned: true);
            }
            _current?.Dispose();
            _current = null;
            _hasCurrent = false;
            if (new RuntimeObject(_enumerator.Target).InvokeUnbox<byte>("MoveNext") == 0) return false;
            nint current = new RuntimeObject(_enumerator.Target).Invoke("get_Current");
            if (current != 0) _current = new(current, pinned: true);
            _hasCurrent = true;
            return true;
        }
        public void Reset() => throw new NotSupportedException("Create a new target enumerator instead of resetting it.");
        public void Dispose()
        {
            if (_disposed) return;
            using var attachment = RuntimeManager.Attach();
            try
            {
                if (_enumerator is not null)
                {
                    var value = new RuntimeObject(_enumerator.Target);
                    if (RuntimeManager.GetObjectClass(value.Ptr)?.GetMethod("Dispose", 0) is not null) value.InvokeVoid("Dispose");
                }
            }
            finally
            {
                _current?.Dispose(); _current = null;
                _enumerator?.Dispose(); _enumerator = null;
                _collection.Dispose();
                _hasCurrent = false;
                _disposed = true;
            }
        }
    }
}

public sealed class UnmanagedEnumerable<T>(nint ptr) : IEnumerable<T> where T : UnmanagedObject
{
    public nint Ptr { get; } = ptr;
    public UnmanagedEnumerable(RuntimeObject obj) : this(obj.Ptr) { }
    public UnmanagedEnumerable(UnmanagedEnumerable value) : this(value.Ptr) { }
    public bool IsValid => Ptr != 0;
    public int Count => new UnmanagedEnumerable(Ptr).Count;
    public IEnumerator<T> GetEnumerator()
    {
        foreach (var value in new UnmanagedEnumerable(Ptr))
            yield return value.IsValid ? new RuntimeObject<T>(value).GetInstance() : null!;
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public T?[] ToArray() => Enumerable.ToArray(this)!;
    public static implicit operator UnmanagedEnumerable<T>(nint ptr) => new(ptr);
    public static implicit operator UnmanagedEnumerable<T>(RuntimeObject obj) => new(obj);
    public static implicit operator UnmanagedEnumerable<T>(UnmanagedEnumerable value) => new(value);
    public static implicit operator nint(UnmanagedEnumerable<T> value) => value.Ptr;
    public static implicit operator UnmanagedEnumerable(UnmanagedEnumerable<T> value) => new(value.Ptr);
}
