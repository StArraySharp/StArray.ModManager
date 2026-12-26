using StArray.ModManager.Hosting;
using StArray.ModManager.ImGui;

namespace StArray.ModManager.Remake.Tests;

public class LoadedModIndexTests
{
    [Test]
    public void SiblingEntriesMatchOnlyTheirOwnAssembly()
    {
        var provider = new ModSnapshot("input", "Input", "1", "mods") { AssemblyPath = "mods/input.dll" };
        var probe = new ModSnapshot("test", "Test", "1", "mods") { AssemblyPath = "mods/test.dll" };
        var both = new LoadedModIndex([provider, probe]);
        Assert.That(both.Find("mods/input.dll"), Is.SameAs(provider));
        Assert.That(both.Find("mods/test.dll"), Is.SameAs(probe));
        Assert.That(new LoadedModIndex([provider]).Find("mods/test.dll"), Is.Null);
    }

    [Test]
    public void DirectoryFallbackRequiresUniquePathlessSnapshot()
    {
        var a = new ModSnapshot("a", "A", "1", "mods/");
        var b = new ModSnapshot("b", "B", "1", "mods");
        Assert.That(new LoadedModIndex([a]).Find("mods/a.dll"), Is.SameAs(a));
        Assert.That(new LoadedModIndex([a, b]).Find("mods/a.dll"), Is.Null);
    }
}
