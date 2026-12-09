using ImGui4NET;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.ImGui;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed unsafe class ImGuiFrameSinkTests
{
    private static GraphicsFrame Frame(long generation = 1) => new(
        new GraphicsSurface(GraphicsApi.Direct3D11, 123), 1, 2, 123, 0, 640, 360, generation);

    // Exercises the actual ImGui native context/frame ABI while replacing only GPU submission.
    private sealed class Renderer : IImGuiRenderer
    {
        public int Draws, Disposals;
        public bool FailRelease;
        public void NewFrame() => ImFontAtlas.Build(Gui.GetIO()->Fonts);
        public void Render(ImDrawData* drawData, in GraphicsFrame frame)
        {
            Assert.That(drawData != null, Is.True);
            Assert.That(drawData->DisplaySize.x, Is.EqualTo(640));
            Draws++;
        }
        public void Dispose()
        {
            if (FailRelease) throw new TimeoutException("GPU work is still pending");
            Disposals++;
        }
    }

    [Test]
    public void NativeContextRestoredAfterDrawFailureAndNextFrameRemainsValid()
    {
        var external = Gui.CreateContext();
        try
        {
            Gui.SetCurrentContext(external);
            bool fail = true;
            var renderer = new Renderer();
            using var sink = new ImGuiFrameSink(new ImGuiFrontendOptions
            {
                Draw = _ => { if (fail) throw new InvalidOperationException("drawing failed"); }
            }, _ => renderer);
            Assert.Throws<InvalidOperationException>(() => sink.Render(Frame()));
            Assert.That((nint)Gui.GetCurrentContext(), Is.EqualTo((nint)external));
            fail = false;
            sink.Render(Frame());
            Assert.That(renderer.Draws, Is.EqualTo(1));
            sink.Release(Frame().Surface);
            Assert.That(renderer.Disposals, Is.EqualTo(1));
        }
        finally { Gui.DestroyContext(external); }
    }

    [Test]
    public void FailedGpuReleaseRetainsSessionAndResourcesForRetry()
    {
        var renderer = new Renderer();
        using var sink = new ImGuiFrameSink(new ImGuiFrontendOptions { Draw = _ => { } }, _ => renderer);
        Assert.That(sink.SendInput(Frame().Surface, _ => { }), Is.False);
        sink.Render(Frame());
        renderer.FailRelease = true;
        Assert.Throws<TimeoutException>(() => sink.Release(Frame().Surface));
        Assert.That(sink.SendInput(Frame().Surface, _ => { }), Is.True);
        renderer.FailRelease = false;
        sink.Release(Frame().Surface);
        Assert.That(renderer.Disposals, Is.EqualTo(1));
        Assert.That(sink.SendInput(Frame().Surface, _ => { }), Is.False);
    }

    [Test]
    public void GenerationChangeRetiresOldRendererAndMinimizedFrameDoesNotInitialize()
    {
        var renderers = new List<Renderer>();
        using var sink = new ImGuiFrameSink(new ImGuiFrontendOptions { Draw = _ => { } }, _ =>
        {
            var renderer = new Renderer();
            renderers.Add(renderer);
            return renderer;
        });
        sink.Render(Frame() with { Width = 0 });
        Assert.That(renderers, Is.Empty);
        sink.Render(Frame());
        sink.Render(Frame(2));
        Assert.That(renderers.Count, Is.EqualTo(2));
        Assert.That(renderers[0].Disposals, Is.EqualTo(1));
        sink.Release(Frame().Surface);
        Assert.That(renderers[1].Disposals, Is.EqualTo(1));
    }
}
