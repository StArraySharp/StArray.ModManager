using System.Diagnostics;
using System.Runtime.InteropServices;
using ImGui4NET;
using StArray.ModManager.Backend.Common.Graphics;
using Gui = ImGui4NET.ImGui;

namespace StArray.ModManager.ImGui;

/// <summary>Platform integration is explicit. Its methods run with this surface's ImGui context selected.</summary>
public interface IImGuiPlatformBackend : IDisposable
{
    void Initialize();
    void NewFrame(in GraphicsFrame frame);
}

public sealed class ImGuiFrontendOptions
{
    /// <summary>Sets up fonts and style for each new context before its first frame.</summary>
    public Action? InitializeContext { get; init; }
    /// <summary>Draws inside the owned ImGui frame. No NewFrame/Render calls may be made here.</summary>
    public required Action<GraphicsFrame> Draw { get; init; }
    public Func<GraphicsFrame, IImGuiPlatformBackend?>? CreatePlatformBackend { get; init; }
    /// <summary>Resolves GL functions for the already current target context. Required for GL/GLES.</summary>
    public Func<GraphicsFrame, string, nint>? GetGlProcAddress { get; init; }
    public string? GlslVersion { get; init; }
    public string? IniFilePath { get; init; }
    public int DirectX12DescriptorCapacity { get; init; } = 128;
}

/// <summary>
/// Owns one ImGui context and renderer per surface. Hook drivers supply frames; constructing
/// this class never creates a window or installs hooks. Vulkan uses its explicit submission contract.
/// </summary>
public sealed unsafe class ImGuiFrameSink : IGraphicsFrameSink, IDisposable
{
    // The supplied native ImGui build uses a process-wide current-context pointer.
    // All frontends in this assembly must serialize selection, drawing and input forwarding.
    internal static readonly object ImGuiGate = new();
    private readonly Dictionary<GraphicsSurface, Session> _sessions = [];
    private readonly ImGuiFrontendOptions _options;
    private readonly Func<GraphicsFrame, IImGuiRenderer>? _rendererFactory;
    private bool _disposed;

    public ImGuiFrameSink(ImGuiFrontendOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Draw);
        if (options.DirectX12DescriptorCapacity < 2)
            throw new ArgumentOutOfRangeException(nameof(options.DirectX12DescriptorCapacity));
        _options = options;
    }

    internal ImGuiFrameSink(ImGuiFrontendOptions options, Func<GraphicsFrame, IImGuiRenderer> rendererFactory)
        : this(options) => _rendererFactory = rendererFactory;

    public void Render(in GraphicsFrame frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0) return; // minimized / absent drawable
        if (frame.Surface.Api == GraphicsApi.Vulkan)
            throw new NotSupportedException("Vulkan requires IVulkanOverlayRenderer and its semaphore submission contract.");
        lock (ImGuiGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var previous = Gui.GetCurrentContext();
            try
            {
                if (_sessions.TryGetValue(frame.Surface, out var old) && !old.Matches(frame))
                {
                    if (previous == old.Context) previous = null;
                    old.Dispose();
                    _sessions.Remove(frame.Surface);
                    old = null;
                }
                if (old is null)
                {
                    old = new Session(frame, _options, _rendererFactory);
                    _sessions.Add(frame.Surface, old);
                }
                old.Render(frame, _options.Draw);
            }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    /// <summary>
    /// Releases GPU work/references synchronously before ResizeBuffers or native surface destruction.
    /// GL/GLES requires the owning GL context to remain current while this method runs.
    /// </summary>
    public void Release(GraphicsSurface surface)
    {
        lock (ImGuiGate)
        {
            var previous = Gui.GetCurrentContext();
            try
            {
                if (_sessions.TryGetValue(surface, out var session))
                {
                    // Do not restore a context which this operation is about to destroy.
                    if (previous == session.Context) previous = null;
                    session.Dispose();
                    _sessions.Remove(surface);
                }
            }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    /// <summary>
    /// Forwards host input under the same context lock. The action must only enqueue ImGui IO events;
    /// it must not draw, start a frame or retain the IO pointer. Returns false before first valid frame.
    /// </summary>
    public bool SendInput(GraphicsSurface surface, ImGuiInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (ImGuiGate)
        {
            if (_disposed || !_sessions.TryGetValue(surface, out var session)) return false;
            var previous = Gui.GetCurrentContext();
            try
            {
                Gui.SetCurrentContext(session.Context);
                action(Gui.GetIO());
                return true;
            }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    /// <summary>
    /// Call Release for GL surfaces on their owning render threads before disposing the sink.
    /// Disposal refuses outstanding GL sessions instead of issuing GL deletes on an arbitrary thread.
    /// </summary>
    public void Dispose()
    {
        lock (ImGuiGate)
        {
            if (_disposed) return;
            if (_sessions.Keys.Any(x => x.Api is GraphicsApi.OpenGL or GraphicsApi.OpenGLES))
                throw new InvalidOperationException("Release GL surfaces on the render thread with their context current before disposing.");
            foreach (var surface in _sessions.Keys.ToArray()) Release(surface);
            _disposed = true;
        }
    }

    private sealed class Session : IDisposable
    {
        internal ImGuiContext* Context;
        private readonly GraphicsFrame _initial;
        private IImGuiRenderer? _renderer;
        private IImGuiPlatformBackend? _platform;
        private nint _iniFile;
        private long _lastFrame = Stopwatch.GetTimestamp();

        internal Session(in GraphicsFrame frame, ImGuiFrontendOptions options, Func<GraphicsFrame, IImGuiRenderer>? rendererFactory)
        {
            _initial = frame;
            Context = Gui.CreateContext();
            if (Context == null) throw new InvalidOperationException("ImGui.CreateContext returned null.");
            try
            {
                Gui.SetCurrentContext(Context);
                if (options.IniFilePath is { Length: > 0 } iniPath)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
                    _iniFile = Marshal.StringToCoTaskMemUTF8(iniPath);
                    Gui.GetIO()->IniFilename = (sbyte*)_iniFile;
                }
                else
                    Gui.GetIO()->IniFilename = null;
                Gui.StyleColorsDark();
                _platform = options.CreatePlatformBackend?.Invoke(frame);
                _platform?.Initialize();
                options.InitializeContext?.Invoke();
                _renderer = rendererFactory is not null ? rendererFactory(frame) : frame.Surface.Api switch
                {
                    GraphicsApi.OpenGL or GraphicsApi.OpenGLES => new OpenGlImGuiRenderer(frame, options),
                    GraphicsApi.Direct3D11 => new DirectX11ImGuiRenderer(frame),
                    GraphicsApi.Direct3D12 => new DirectX12ImGuiRenderer(frame, options.DirectX12DescriptorCapacity),
                    _ => throw new NotSupportedException($"No ImGui renderer configured for {frame.Surface.Api}.")
                };
            }
            catch { Dispose(); throw; }
        }

        internal bool Matches(in GraphicsFrame frame) =>
            _initial.Device == frame.Device && _initial.Context == frame.Context &&
            _initial.CommandQueue == frame.CommandQueue &&
            (_initial.Surface.Api is GraphicsApi.OpenGL or GraphicsApi.OpenGLES || _initial.Generation == frame.Generation);

        internal void Render(in GraphicsFrame frame, Action<GraphicsFrame> draw)
        {
            Gui.SetCurrentContext(Context);
            var now = Stopwatch.GetTimestamp();
            var io = Gui.GetIO();
            io->DeltaTime = (float)Math.Clamp(Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds, 0.000001, 0.1);
            _lastFrame = now;
            io->DisplaySize = new ImVec2 { x = frame.Width, y = frame.Height };
            io->DisplayFramebufferScale = new ImVec2 { x = 1, y = 1 };
            _renderer!.NewFrame();
            _platform?.NewFrame(frame);
            Gui.NewFrame();
            try { draw(frame); }
            catch { Gui.EndFrame(); throw; }
            Gui.Render();
            _renderer.Render(Gui.GetDrawData(), frame);
        }

        public void Dispose()
        {
            if (Context == null) return;
            Gui.SetCurrentContext(Context);
            // Renderer disposal must complete before the platform and context are destroyed.
            _renderer?.Dispose();
            _renderer = null;
            _platform?.Dispose();
            _platform = null;
            Gui.DestroyContext(Context);
            if (_iniFile != 0)
            {
                Marshal.FreeCoTaskMem(_iniFile);
                _iniFile = 0;
            }
            Context = null;
        }
    }
}

public unsafe delegate void ImGuiInputAction(ImGuiIO* io);

internal unsafe interface IImGuiRenderer : IDisposable
{
    void NewFrame();
    void Render(ImDrawData* drawData, in GraphicsFrame frame);
}
