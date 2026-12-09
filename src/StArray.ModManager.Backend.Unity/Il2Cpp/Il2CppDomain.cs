using System.Diagnostics;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Il2Cpp;

/// <summary>A borrowed IL2CPP domain; it never initializes or shuts down the target runtime.</summary>
public unsafe class Il2CppDomain : IAppDomain
{
    private static readonly object CurrentLock = new();
    private static Il2CppDomain? _current;
    [ThreadStatic] private static nint _attachedThread;
    [ThreadStatic] private static nint _attachedDomain;
    [ThreadStatic] private static int _attachmentDepth;
    [ThreadStatic] private static bool _ownsAttachment;
    [ThreadStatic] private static IIl2CppRuntimeApi? _attachmentApi;

    public nint Ptr { get; }
    public bool IsValid => Ptr != 0;
    public Il2CppDomain(nint ptr) => Ptr = ptr;
    public static event Action<string, nint>? AssemblyLoad;

    public static Il2CppDomain? Current
    {
        get
        {
            var current = Volatile.Read(ref _current);
            if (current is not null) return current;
            lock (CurrentLock)
            {
                if (_current is not null) return _current;
                var ptr = Il2CppRuntimeApi.Current.DomainGet();
                if (ptr == 0) return null;
                return _current = new Il2CppDomain(ptr);
            }
        }
    }

    internal static void ResetCachedState()
    {
        lock (CurrentLock) _current = null;
        _attachedThread = _attachedDomain = 0;
        _attachmentDepth = 0;
        _ownsAttachment = false;
        _attachmentApi = null;
    }

    internal static IDisposable AttachCurrentThread()
    {
        var domain = Current ?? throw new InvalidOperationException("The target IL2CPP domain is not ready.");
        domain.ThreadAttach();
        return new ThreadAttachment(domain, Environment.CurrentManagedThreadId);
    }

    public IReadOnlyList<IRuntimeAssembly> GetAssemblies()
    {
        using var attachment = AttachCurrentThread();
        nuint count = 0;
        var assemblies = Il2CppFunctions.il2cpp_domain_get_assemblies(Ptr, ref count);
        int length = checked((int)count);
        if (assemblies == null && length != 0)
            throw new InvalidOperationException("IL2CPP returned a null assembly list with a nonzero count.");
        var result = new List<IRuntimeAssembly>(length);
        for (int i = 0; i < length; i++)
            if (assemblies[i] != 0) result.Add(new Il2CppAssembly(assemblies[i]));
        return result;
    }

    public IRuntimeAssembly? OpenAssembly(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var attachment = AttachCurrentThread();
        var assembly = Il2CppFunctions.il2cpp_domain_assembly_open(Ptr, name);
        if (assembly == 0) return null;
        foreach (var callback in AssemblyLoad?.GetInvocationList() ?? [])
            try { ((Action<string, nint>)callback)(name, assembly); }
            catch (Exception error) { RuntimeManager.ReportDiagnostic("An IL2CPP assembly observer failed.", error); }
        return new Il2CppAssembly(assembly);
    }

    public IRuntimeAssembly? WaitForAssembly(string name, int timeoutMs = 5000)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutMs);
        long started = Stopwatch.GetTimestamp();
        do
        {
            var assembly = OpenAssembly(name);
            if (assembly is not null) return assembly;
            var remaining = TimeSpan.FromMilliseconds(timeoutMs) - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) return null;
            Thread.Sleep(remaining < TimeSpan.FromMilliseconds(100) ? remaining : TimeSpan.FromMilliseconds(100));
        } while (true);
    }

    public nint NewString(string str)
    {
        ArgumentNullException.ThrowIfNull(str);
        using var attachment = AttachCurrentThread();
        fixed (char* text = str) return Il2CppFunctions.il2cpp_string_new_utf16(text, str.Length);
    }

    public nint NewArray(nint elementClass, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (elementClass == 0) throw new ArgumentException("An element class is required.", nameof(elementClass));
        using var attachment = AttachCurrentThread();
        return Il2CppFunctions.il2cpp_array_new(elementClass, checked((nuint)length));
    }

    public void ThreadAttach()
    {
        if (Ptr == 0) throw new InvalidOperationException("Cannot attach to an invalid IL2CPP domain.");
        if (_attachmentDepth > 0)
        {
            if (_attachedDomain != Ptr) throw new InvalidOperationException("A different target domain owns the current attachment scope.");
            _attachmentDepth = checked(_attachmentDepth + 1);
            return;
        }
        var api = Il2CppRuntimeApi.Current;
        var thread = api.ThreadCurrent();
        bool ownsAttachment = thread == 0;
        if (ownsAttachment) thread = api.ThreadAttach(Ptr);
        if (thread == 0) throw new InvalidOperationException("IL2CPP rejected thread attachment.");
        _attachedThread = thread;
        _attachedDomain = Ptr;
        _attachmentDepth = 1;
        _ownsAttachment = ownsAttachment;
        _attachmentApi = api;
    }

    public void ThreadDetach()
    {
        if (_attachmentDepth == 0) return;
        if (_attachedDomain != Ptr) throw new InvalidOperationException("This domain does not own the current attachment scope.");
        if (_attachmentDepth > 1) { _attachmentDepth--; return; }
        // Keep ownership if native detach fails, allowing a retry on the same thread.
        if (_ownsAttachment && _attachedThread != 0) _attachmentApi!.ThreadDetach(_attachedThread);
        _attachedThread = _attachedDomain = 0;
        _attachmentDepth = 0;
        _ownsAttachment = false;
        _attachmentApi = null;
    }

    private sealed class ThreadAttachment(Il2CppDomain domain, int thread) : IDisposable
    {
        private Il2CppDomain? _domain = domain;
        public void Dispose()
        {
            if (_domain is null) return;
            if (Environment.CurrentManagedThreadId != thread)
                throw new InvalidOperationException("Dispose IL2CPP attachment on its acquiring thread; do not await inside it.");
            _domain.ThreadDetach();
            _domain = null;
        }
    }
}
