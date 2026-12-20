using System.Runtime.Loader;
using StArray.ModManager.Hosting;
using StArray.ModManager.Backend.Common.Lifetimes;
using StArray.ModManager.Lifetimes;
using StArray.ModManager.Mods;
using StArray.ModManager.Runtime;

namespace StArray.ModManager.Remake.Tests;

[NonParallelizable]
public sealed class HostTests
{
    [Test]
    public async Task StartsDependenciesThenStopsInReverseOrderAndReleasesResources()
    {
        var calls = new List<string>();
        await using var host = ModManagerHost.CreateBuilder().AddPlugin(new Plugin("child", calls, ["base"]))
            .AddPlugin(new Plugin("base", calls)).Build();
        await host.StartAsync();
        Assert.That(host.State, Is.EqualTo(HostState.Running));
        Assert.That(calls, Is.EqualTo(new[] { "+base", "+child" }));
        await host.StopAsync();
        Assert.That(calls, Is.EqualTo(new[] { "+base", "+child", "-child", "dispose:child", "-base", "dispose:base" }));
        Assert.That(host.Mods, Is.Empty);
    }

    [Test]
    public async Task DeepDependenciesStartAndUnwindInOrder()
    {
        const int count = 10000;
        var calls = new List<string>();
        var builder = ModManagerHost.CreateBuilder();
        for (int i = 0; i < count; i++)
            builder.AddPlugin(new Plugin(i.ToString("D5"), calls, i + 1 < count ? [(i + 1).ToString("D5")] : []));
        await using var host = builder.Build();
        await host.StartAsync();
        Assert.That(calls, Is.EqualTo(Enumerable.Range(0, count).Reverse().Select(i => $"+{i:D5}")));
        calls.Clear();
        await host.StopAsync();
        Assert.That(calls, Is.EqualTo(Enumerable.Range(0, count).SelectMany(i => new[] { $"-{i:D5}", $"dispose:{i:D5}" })));
    }

    [Test]
    public async Task CancellationDuringLastLoadUnwindsStartedModsAndReleasesHost()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = new List<string>();
        await using var host = ModManagerHost.CreateBuilder()
            .AddPlugin(new Plugin("last", calls, loaded: cancellation.Cancel)).Build();
        Assert.ThrowsAsync<OperationCanceledException>(() => host.StartAsync(cancellation.Token));
        Assert.That(calls, Is.EqualTo(new[] { "+last", "-last", "dispose:last" }));
        await using var next = ModManagerHost.CreateBuilder().Build();
        await next.StartAsync();
    }

    [TestCase("missing")]
    [TestCase("cycle")]
    [TestCase("duplicate")]
    public async Task InvalidDependencyGraphRunsNoPluginCode(string scenario)
    {
        var calls = new List<string>();
        var builder = ModManagerHost.CreateBuilder().AddPlugin(new Plugin("a", calls, ["b"]));
        if (scenario == "cycle") builder.AddPlugin(new Plugin("b", calls, ["a"]));
        if (scenario == "duplicate") builder.AddPlugin(new Plugin("a", calls));
        await using var host = builder.Build();
        Assert.ThrowsAsync<InvalidDataException>(async () => await host.StartAsync());
        Assert.That(calls, Is.Empty);
        Assert.That(host.State, Is.EqualTo(HostState.Faulted));
    }

    [Test]
    public async Task PartialOnLoadIsUnwoundAndActiveSlotReleased()
    {
        var calls = new List<string>();
        await using var failed = ModManagerHost.CreateBuilder().AddPlugin(new Plugin("a", calls, fail: true)).Build();
        Assert.ThrowsAsync<InvalidOperationException>(async () => await failed.StartAsync());
        Assert.That(calls, Is.EqualTo(new[] { "+a", "-a", "dispose:a" }));
        await using var next = ModManagerHost.CreateBuilder().Build();
        await next.StartAsync();
    }

    [Test]
    public async Task MalformedModDependencyManifestFailsAndReleasesTheActiveHostSlot()
    {
        var fixture = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures");
        var directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "modmanager-malformed-deps-" + Guid.NewGuid().ToString("N")));
        var package = Path.Combine(directory, "package");
        var failedData = Path.Combine(directory, "failed-data");
        Directory.CreateDirectory(package);
        try
        {
            File.Copy(Path.Combine(fixture, "SampleMod.dll"), Path.Combine(package, "SampleMod.dll"));
            await File.WriteAllTextAsync(Path.Combine(package, "SampleMod.deps.json"), "{ invalid dependency manifest");
            await using var failed = ModManagerHost.CreateBuilder()
                .AddModDirectory(package, 0).UseModDataDirectory(failedData).Build();

            // This runs under dotnet's initialized hostpolicy. A broken package must not
            // silently use the native-host fallback and execute the otherwise valid Mod.
            Assert.ThrowsAsync<InvalidOperationException>(async () => await failed.StartAsync());
            Assert.Multiple(() =>
            {
                Assert.That(failed.State, Is.EqualTo(HostState.Faulted));
                Assert.That(failed.Mods, Is.Empty);
                Assert.That(Directory.Exists(failedData), Is.False, "The invalid package must fail before SampleMod.OnLoad.");
            });

            // Recover before disposing the failed Host, proving startup itself relinquished
            // the process-wide slot rather than depending on caller cleanup to release it.
            await using var next = ModManagerHost.CreateBuilder()
                .AddModDirectory(fixture, 0).UseModDataDirectory(Path.Combine(directory, "next-data")).Build();
            await next.StartAsync();
            Assert.That(next.State, Is.EqualTo(HostState.Running));
            Assert.That(next.Mods.Single().Id, Is.EqualTo("sample"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task RejectsConcurrentHostButAllowsStartAfterFirstStops()
    {
        await using var first = ModManagerHost.CreateBuilder().Build();
        await using var second = ModManagerHost.CreateBuilder().Build();
        await first.StartAsync();
        Assert.ThrowsAsync<InvalidOperationException>(async () => await second.StartAsync());
        await first.StopAsync();
        await second.StartAsync();
    }

    [Test]
    public async Task DiscoveryDoesNotLoadCodeAndLegacyEntryLoadsThroughSharedContract()
    {
        var fixture = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures");
        var data = Path.Combine(Path.GetTempPath(), "modmanager-remake-" + Guid.NewGuid().ToString("N"));
        try
        {
            var source = new DirectoryModSource(fixture, 0);
            var candidates = new List<ModCandidate>();
            await foreach (var candidate in source.DiscoverAsync()) candidates.Add(candidate);
            Assert.That(candidates, Has.Count.EqualTo(1));
            Assert.That(AssemblyLoadContext.All.SelectMany(c => c.Assemblies).Any(a => a.GetName().Name == "SampleMod"), Is.False);
            await using var host = ModManagerHost.CreateBuilder().AddModSource(source).UseModDataDirectory(data).Build();
            await host.StartAsync();
            Assert.That(host.Mods.Single().Id, Is.EqualTo("sample"));
            await host.StopAsync();
            Assert.That(File.ReadAllText(Directory.GetFiles(data, "lifecycle.txt", SearchOption.AllDirectories).Single()), Is.EqualTo("loaded|unloaded"));
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }

    [Test]
    public async Task ManifestEntryCannotEscapePackageDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "modmanager-source-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "mod.json"), "{\"assembly\":\"../outside.dll\"}");
            Assert.ThrowsAsync<InvalidDataException>(async () =>
            { await foreach (var _ in new DirectoryModSource(directory).DiscoverAsync()) { } });
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task StoppedHostDoesNotRootCollectibleModContext()
    {
        var data = Path.Combine(Path.GetTempPath(), "modmanager-unload-" + Guid.NewGuid().ToString("N"));
        try
        {
            var weak = await LoadAndRetireFixture(data);
            for (var i = 0; i < 10 && weak.IsAlive; i++)
            { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            Assert.That(weak.IsAlive, Is.False);
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> LoadAndRetireFixture(string data)
    {
        // Clear previously retired fixture contexts before identifying this run's context.
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await using var host = ModManagerHost.CreateBuilder()
            .AddModDirectory(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures"), 0)
            .UseModDataDirectory(data).Build();
        await host.StartAsync();
        var weak = new WeakReference(AssemblyLoadContext.All.Single(c =>
            c.Name?.StartsWith("Mod:SampleMod:", StringComparison.Ordinal) == true));
        await host.StopAsync();
        return weak;
    }

    [Test]
    public void ScopeRetainsFailedResourceAndItsDependenciesUntilRetry()
    {
        var calls = new List<string>();
        var scope = new ResourceScope();
        bool fail = true;
        scope.Own(new Callback(() => calls.Add("last")));
        scope.Own(new Callback(() => { if (fail) throw new InvalidOperationException(); calls.Add("retry"); }));
        scope.Own(new Callback(() => calls.Add("first")));
        Assert.Throws<AggregateException>(scope.Dispose);
        Assert.That(calls, Is.EqualTo(new[] { "first" }));
        fail = false;
        scope.Dispose();
        Assert.That(calls, Is.EqualTo(new[] { "first", "retry", "last" }));
        Assert.Throws<ObjectDisposedException>(() => scope.Own(new Callback(() => { })));
    }

    [Test]
    public async Task FailedResourceCleanupRetainsHostAndDependenciesUntilRetrySucceeds()
    {
        var calls = new List<string>();
        var resource = new RetryResource(calls) { FailRelease = true };
        await using var host = ModManagerHost.CreateBuilder()
            .AddPlugin(new Plugin("base", calls))
            .AddPlugin(new Plugin("child", calls, ["base"], additionalResource: resource)).Build();
        await host.StartAsync();
        Assert.ThrowsAsync<AggregateException>(async () => await host.StopAsync());
        Assert.That(host.State, Is.EqualTo(HostState.Faulted));
        Assert.That(host.Mods, Has.Count.EqualTo(2));
        Assert.That(calls, Does.Not.Contain("-base"));
        await using var other = ModManagerHost.CreateBuilder().Build();
        Assert.ThrowsAsync<InvalidOperationException>(async () => await other.StartAsync());
        resource.FailRelease = false;
        await host.StopAsync();
        Assert.That(host.State, Is.EqualTo(HostState.Stopped));
        Assert.That(calls.Count(c => c == "-child"), Is.EqualTo(1));
        Assert.That(calls.Count(c => c == "dispose:child"), Is.EqualTo(1));
        Assert.That(calls, Does.Contain("-base"));
        await other.StartAsync();
    }

    [Test]
    public async Task QuiesceFailureDelaysOnUnloadAndDisposalCanBeRetried()
    {
        var calls = new List<string>();
        var resource = new RetryResource(calls) { FailQuiesce = true };
        var host = ModManagerHost.CreateBuilder()
            .AddPlugin(new Plugin("a", calls, additionalResource: resource)).Build();
        await host.StartAsync();
        Assert.ThrowsAsync<AggregateException>(async () => await host.DisposeAsync());
        Assert.That(host.State, Is.EqualTo(HostState.Faulted));
        Assert.That(calls, Does.Not.Contain("-a"));
        Assert.That(calls, Does.Not.Contain("resource-release"));
        resource.FailQuiesce = false;
        await host.DisposeAsync();
        Assert.That(host.State, Is.EqualTo(HostState.Disposed));
        Assert.That(calls.IndexOf("quiesced"), Is.LessThan(calls.IndexOf("-a")));
        Assert.That(calls.IndexOf("-a"), Is.LessThan(calls.IndexOf("resource-release")));
    }

    [Test]
    public void ScopeTracksResourceIdentityEvenIfDifferentOwnersCompareEqual()
    {
        var first = new EqualResource { Fail = true };
        var second = new EqualResource();
        var scope = new ResourceScope();
        scope.Own(first);
        scope.Own(second);
        Assert.Throws<AggregateException>(scope.Dispose);
        first.Fail = false;
        scope.Dispose();
        Assert.That(first.Calls, Is.EqualTo(2));
        Assert.That(second.Calls, Is.EqualTo(1));
    }

    private sealed class Plugin(string id, List<string> calls, string[]? dependencies = null, bool fail = false,
        IDisposable? additionalResource = null, Action? loaded = null) : IContextualModPlugin
    {
        public string Id => id;
        public string Name => id;
        public string Version => "1.0.0";
        public string Author => "Tests";
        public string Description => "";
        public IReadOnlyList<string> Dependencies => dependencies ?? [];
        public void OnLoad() => throw new InvalidOperationException("Wrong overload");
        public void OnLoad(IModContext context)
        {
            calls.Add("+" + id);
            context.Own(new Callback(() => calls.Add("dispose:" + id)));
            if (additionalResource is not null) context.Own(additionalResource);
            loaded?.Invoke();
            if (fail) throw new InvalidOperationException("Partial initialization");
        }
        public void OnUnload() => calls.Add("-" + id);
    }
    private sealed class RetryResource(List<string> calls) : IDisposable, IQuiescentResource
    {
        public bool FailQuiesce, FailRelease;
        public void Quiesce()
        {
            if (FailQuiesce) throw new TimeoutException("An owner callback is still running.");
            calls.Add("quiesced");
        }
        public void Dispose()
        {
            if (FailRelease) throw new TimeoutException("GPU work is still pending.");
            calls.Add("resource-release");
        }
    }
    private sealed class EqualResource : IDisposable
    {
        public bool Fail;
        public int Calls;
        public void Dispose() { Calls++; if (Fail) throw new TimeoutException(); }
        public override bool Equals(object? obj) => obj is EqualResource;
        public override int GetHashCode() => 0;
    }
    private sealed class Callback(Action action) : IDisposable { public void Dispose() => action(); }
}
