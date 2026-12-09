using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;

namespace StArray.ModManager.Remake.Tests;

[NonParallelizable]
public sealed class GeneratedHookTests
{
    [Test]
    public async Task GeneratedHooksDrainAndCanBeReinstalledByANewModLoadContext()
    {
        var native = NativeHookTestCode.AllocateByteReader();
        var managed = NativeHookTestCode.AllocateByteReader();
        using var coordinator = new SeamCooperativeCoordinator();
        var services = new Services(new SeamNativeHookFactory(coordinator), native, managed);
        for (int iteration = 0; iteration < 2; iteration++)
        {
            await using var host = ModManagerHost.CreateBuilder().AddModSource(new HookModSource())
                .UseServices(services).Build();
            await host.StartAsync();
            Assert.That(Call(native, coordinator), Is.EqualTo(17));
            Assert.That(Call(managed, coordinator), Is.EqualTo(27));
            await host.StopAsync();
            Assert.That(Call(native, coordinator), Is.EqualTo(7));
            Assert.That(Call(managed, coordinator), Is.EqualTo(7));
        }
    }

    private static unsafe int Call(nint address, SeamCooperativeCoordinator coordinator)
    {
        byte value = 7;
        using var execution = coordinator.EnterExecution();
        return ((delegate* unmanaged[Cdecl]<byte*, int>)address)(&value);
    }

    private sealed class HookModSource : IModSource
    {
        public IAsyncEnumerable<ModCandidate> DiscoverAsync(CancellationToken cancellationToken = default) =>
            new[] { new ModCandidate(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "SampleMod.dll"),
                "SampleMod.GeneratedHookMod") }.ToAsyncEnumerable();
    }

    private sealed class Services(INativeHookFactory factory, nint native, nint managed)
        : IServiceProvider, IUnmanagedHookResolver
    {
        public object? GetService(Type type) => type == typeof(INativeHookFactory) ? factory
            : type == typeof(IUnmanagedHookResolver) ? this : null;

        public nint Resolve(string assembly, string @namespace, string type, string method,
            int parameterCount, string[]? parameterTypeNames)
        {
            if (method == "Native") return native;
            Assert.That((assembly, @namespace, type, method, parameterCount),
                Is.EqualTo(("Fixture", "Tests", "Target", "Managed", 1)));
            Assert.That(parameterTypeNames, Is.EqualTo(new[] { "System.Int32" }));
            return managed;
        }
    }
}
