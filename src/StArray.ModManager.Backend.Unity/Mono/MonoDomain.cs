using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Mono;

/// <summary>A borrowed domain in the application's existing Mono runtime.</summary>
public class MonoDomain : IAppDomain
{
    private static readonly object CurrentGate = new();
    private static MonoDomain? _current;
    [ThreadStatic] private static nint _thread;
    [ThreadStatic] private static nint _domain;
    [ThreadStatic] private static int _depth;
    [ThreadStatic] private static bool _ownsThread;
    [ThreadStatic] private static IMonoRuntimeApi? _attachmentApi;

    public nint Ptr { get; }
    public bool IsValid => Ptr != 0;
    public MonoDomain(nint ptr) => Ptr = ptr;
    public static event Action<string, nint>? AssemblyLoad;

    internal static void OnAssemblyLoad(string name, nint assembly)
    {
        var handlers = AssemblyLoad;
        if (handlers is null) return;
        foreach (Action<string, nint> handler in handlers.GetInvocationList())
            try { handler(name, assembly); }
            catch (Exception error) { RuntimeManager.ReportDiagnostic("A Mono assembly-load subscriber failed.", error); }
    }

    public static MonoDomain? Current
    {
        get
        {
            var current = Volatile.Read(ref _current);
            if (current is not null) return current;
            lock (CurrentGate)
            {
                if (_current is not null) return _current;
                var ptr = MonoRuntimeApi.Current.DomainGet();
                if (ptr == 0) return null; // Unity may still be initializing; retry later.
                return _current = new MonoDomain(ptr);
            }
        }
    }

    internal static void ResetCachedState()
    {
        lock (CurrentGate) _current = null;
        _thread = _domain = 0;
        _depth = 0;
        _ownsThread = false;
        _attachmentApi = null;
    }

    public void ThreadAttach()
    {
        if (Ptr == 0) throw new InvalidOperationException("The Mono domain is not ready.");
        if (_depth > 0)
        {
            if (_domain != Ptr) throw new InvalidOperationException("Cannot nest attachments to different Mono domains.");
            _depth++;
            return;
        }
        var api = MonoRuntimeApi.Current;
        var thread = api.ThreadCurrent();
        bool owns = thread == 0;
        if (owns) thread = api.ThreadAttach(Ptr);
        if (thread == 0) throw new InvalidOperationException("Mono refused to attach the current thread.");
        _thread = thread;
        _domain = Ptr;
        _ownsThread = owns;
        _attachmentApi = api;
        _depth = 1;
    }

    public void ThreadDetach()
    {
        if (_depth == 0) return;
        if (_domain != Ptr) throw new InvalidOperationException("Detach must match the current Mono domain.");
        if (_depth > 1) { _depth--; return; }
        // Retain ownership if native detach throws, so an explicit retry is possible.
        if (_ownsThread) _attachmentApi!.ThreadDetach(_thread);
        _thread = _domain = 0;
        _depth = 0;
        _ownsThread = false;
        _attachmentApi = null;
    }

    internal IDisposable Attach()
    {
        ThreadAttach();
        return new Attachment(this, Environment.CurrentManagedThreadId);
    }

    private sealed class Attachment(MonoDomain domain, int threadId) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            if (threadId != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("A Mono attachment must be disposed on the thread that acquired it.");
            domain.ThreadDetach();
            _disposed = true;
        }
    }

    internal static IDisposable AttachCurrent()
        => (Current ?? throw new InvalidOperationException("The Mono domain is not ready.")).Attach();

    public IRuntimeAssembly? OpenAssembly(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var attachment = Attach();
        string searchName = NormalizeAssemblyName(name)!;
        var existing = GetAssemblies().FirstOrDefault(a =>
            string.Equals(NormalizeAssemblyName(a.Name), searchName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var assembly = MonoFunctions.MonoDomainAssemblyOpen(Ptr, name);
        if (assembly == 0) return null;
        OnAssemblyLoad(name, assembly);
        return new MonoAssembly(assembly);
    }

    internal static string? NormalizeAssemblyName(string? name)
    {
        if (name is null) return null;
        string file = Path.GetFileName(name);
        // Dots are part of simple assembly names, e.g. UnityEngine.CoreModule.
        return file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
               file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }

    public IReadOnlyList<IRuntimeAssembly> GetAssemblies()
    {
        using var attachment = Attach();
        var result = new List<IRuntimeAssembly>();
        MonoFunctions.MonoAssemblyForeach(assembly => result.Add(new MonoAssembly(assembly)));
        return result;
    }

    public nint NewString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        using var attachment = Attach();
        return MonoRuntimeApi.Current.StringNew(Ptr, text);
    }

    public nint NewArray(nint elementClass, int length)
    {
        if (elementClass == 0) throw new ArgumentException("An array requires a valid element class.", nameof(elementClass));
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        using var attachment = Attach();
        return MonoFunctions.MonoArrayNew(Ptr, elementClass, checked((nuint)length));
    }
}
