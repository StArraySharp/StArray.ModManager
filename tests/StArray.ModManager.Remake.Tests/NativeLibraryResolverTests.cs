using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using StArray.ModManager.Backend.Common.Native;

namespace StArray.ModManager.Remake.Tests;

public sealed class NativeLibraryResolverTests
{
    [DllImport("remake_test_kernel", EntryPoint = "GetCurrentProcessId")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetTestProcessId();
    [DllImport("remake_test_user", EntryPoint = "GetDoubleClickTime")]
    private static extern uint GetTestDoubleClickTime();

    [Test]
    public void RealPInvokesInOneAssemblyUseDifferentSearchCallbacks()
    {
        if (!OperatingSystem.IsWindows()) Assert.Ignore("Uses Windows system DLLs; dispatcher tests are cross-platform.");
        var calls = new List<string>();
        var assembly = typeof(NativeLibraryResolverTests).Assembly;
        using var kernel = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
        {
            if (request.LibraryName != "remake_test_kernel") return 0;
            calls.Add(request.LibraryName);
            Assert.That(request.SearchPath, Is.EqualTo(DllImportSearchPath.System32));
            // Keep system libraries loaded for process lifetime: the CLR caches these P/Invoke bindings.
            return NativeLibrary.Load("kernel32.dll");
        });
        using var user = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
        {
            if (request.LibraryName != "remake_test_user") return 0;
            calls.Add(request.LibraryName);
            return NativeLibrary.Load("user32.dll");
        });
        Assert.That(GetTestProcessId(), Is.EqualTo((uint)Environment.ProcessId));
        Assert.That(GetTestDoubleClickTime(), Is.GreaterThan(0));
        Assert.That(calls, Is.EqualTo(new[] { "remake_test_kernel", "remake_test_user" }));
    }

    private static Assembly NewAssembly()
    {
        var context = new AssemblyLoadContext($"ResolverTest{Guid.NewGuid():N}", isCollectible: true);
        var assembly = context.LoadFromAssemblyPath(typeof(NativeLibraryResolver).Assembly.Location);
        context.Unload();
        return assembly;
    }

    [Test]
    public void MultipleLibrariesCallbacksPriorityFlagsAndFallback()
    {
        var assembly = NewAssembly();
        var calls = new List<string>();
        using var low = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
        { calls.Add("low:" + request.LibraryName); return request.LibraryName == "a" ? 123 : 0; });
        using var high = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
        {
            calls.Add("high:" + request.LibraryName);
            Assert.That(request.ImportingAssembly, Is.SameAs(assembly));
            Assert.That(request.SearchPath, Is.EqualTo(DllImportSearchPath.SafeDirectories));
            return request.LibraryName == "b" ? 456 : 0;
        }, priority: 10);
        Assert.That(NativeLibraryResolver.Resolve("a", assembly, DllImportSearchPath.SafeDirectories), Is.EqualTo((nint)123));
        Assert.That(NativeLibraryResolver.Resolve("b", assembly, DllImportSearchPath.SafeDirectories), Is.EqualTo((nint)456));
        Assert.That(NativeLibraryResolver.Resolve("missing", assembly, DllImportSearchPath.SafeDirectories), Is.EqualTo(nint.Zero));
        Assert.That(calls, Is.EqualTo(new[] { "high:a", "low:a", "high:b", "high:missing", "low:missing" }));
    }

    [Test]
    public void ExceptionContinuesAndDisposalRemovesCallback()
    {
        var assembly = NewAssembly();
        var errors = 0;
        using var broken = NativeLibraryResolver.Register(assembly,
            (in NativeLibraryRequest _) => throw new InvalidOperationException(), onError: _ => errors++);
        var good = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest _) => 123);
        Assert.That(NativeLibraryResolver.Resolve("a", assembly, null), Is.EqualTo((nint)123));
        good.Dispose();
        Assert.That(NativeLibraryResolver.Resolve("a", assembly, null), Is.EqualTo(nint.Zero));
        Assert.That(errors, Is.EqualTo(2));
    }

    [Test]
    public void ForeignResolverConflictDoesNotLeaveFalseInstallationRecord()
    {
        var assembly = NewAssembly();
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => 0);
        Assert.Throws<InvalidOperationException>(() => NativeLibraryResolver.Install(assembly));
        Assert.Throws<InvalidOperationException>(() => NativeLibraryResolver.Install(assembly));
    }

    [Test]
    public void SameRequestRecursionFallsBackWithoutOverflow()
    {
        var assembly = NewAssembly();
        using var callback = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest request) =>
            NativeLibraryResolver.Resolve(request.LibraryName, request.ImportingAssembly, request.SearchPath));
        Assert.That(NativeLibraryResolver.Resolve("loop", assembly, null), Is.EqualTo(nint.Zero));
    }

    [Test]
    public async Task DisposalWaitsForActiveCallbackAndPreventsNewInvocations()
    {
        var assembly = NewAssembly();
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        var callback = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest _) =>
        { entered.Set(); finish.Wait(TimeSpan.FromSeconds(10)); return 12; });
        var resolve = Task.Run(() => NativeLibraryResolver.Resolve("a", assembly, null));
        Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
        var dispose = Task.Run(callback.Dispose);
        try
        {
            Assert.That(await Task.WhenAny(dispose, Task.Delay(100)), Is.Not.SameAs(dispose));
        }
        finally { finish.Set(); }
        await Task.WhenAll(resolve, dispose);
        Assert.That(NativeLibraryResolver.Resolve("b", assembly, null), Is.EqualTo(nint.Zero));
    }

    [Test]
    public void CallbackCanUnsubscribeItself()
    {
        var assembly = NewAssembly();
        IDisposable? token = null;
        token = NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest _) => { token!.Dispose(); return 12; });
        Assert.That(NativeLibraryResolver.Resolve("a", assembly, null), Is.EqualTo((nint)12));
        Assert.That(NativeLibraryResolver.Resolve("a", assembly, null), Is.EqualTo(nint.Zero));
    }

    [Test]
    public void InstalledResolverDoesNotRootCollectibleAssembly()
    {
        var weak = RegisterCollectible();
        for (var i = 0; i < 10 && weak.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Assert.That(weak.IsAlive, Is.False);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference RegisterCollectible()
    {
        var assembly = NewAssembly();
        // The value deliberately references the key; CWT ephemeron semantics must still allow collection.
        NativeLibraryResolver.Register(assembly, (in NativeLibraryRequest _) => assembly.IsCollectible ? 1 : 0);
        return new WeakReference(assembly);
    }
}
