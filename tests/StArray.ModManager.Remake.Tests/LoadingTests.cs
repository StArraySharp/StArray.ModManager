using System.Reflection;
using System.Runtime.Loader;
using StArray.ModManager.Loading;
using StArray.ModManager.Runtime;

namespace StArray.ModManager.Remake.Tests;

public sealed class LoadingTests
{
    private static string Fixture => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "SampleMod.dll");

    [Test]
    public void SharedContractsRejectDifferentVersionAndPublicKey()
    {
        var contract = typeof(IModPlugin).Assembly;
        var shared = new Dictionary<string, Assembly> { [contract.GetName().Name!] = contract };
        var context = new ModLoadContext(Fixture, shared);
        try
        {
            var wrongVersion = contract.GetName();
            wrongVersion.Version = new Version(999, 0, 0, 0);
            Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(wrongVersion));
            var wrongKey = contract.GetName();
            wrongKey.SetPublicKeyToken([1, 2, 3, 4, 5, 6, 7, 8]);
            Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(wrongKey));
            Assert.That(context.LoadFromAssemblyName(contract.GetName()), Is.SameAs(contract));
        }
        finally { context.Unload(); }
    }

    [Test]
    public void PrivateHostAssemblyWithSystemPrefixIsNotImplicitlyShared()
    {
        // Construct a host-private dependency using the actual test assembly image. Loading it
        // by its real name must fail in the Mod context unless explicitly shared or packaged.
        var context = new ModLoadContext(Fixture, new Dictionary<string, Assembly>());
        try
        {
            Assert.Throws<FileNotFoundException>(() => context.LoadFromAssemblyName(typeof(LoadingTests).Assembly.GetName()));
            Assert.Throws<FileNotFoundException>(() => context.LoadFromAssemblyName(new AssemblyName("System.ModManagerPrivateDependency")));
            var framework = typeof(Enumerable).Assembly;
            Assert.That(context.LoadFromAssemblyName(framework.GetName()), Is.SameAs(framework));
            Assert.That(AssemblyLoadContext.GetLoadContext(framework), Is.SameAs(AssemblyLoadContext.Default));
        }
        finally { context.Unload(); }
    }
}
