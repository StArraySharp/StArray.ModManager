using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGui4NET;
using ImGui4NET.Backend.Vulkan;
using Silk.NET.Vulkan;
using StArray.ModManager.Backend.Common.Graphics;
using StArray.ModManager.Backend.Common.Graphics.Vulkan;
using Gui = ImGui4NET.ImGui;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace StArray.ModManager.ImGui;

public sealed class VulkanImGuiOptions
{
    public required Action<VulkanPresentFrame> Draw { get; init; }
    public Func<VulkanPresentFrame, IImGuiPlatformBackend?>? CreatePlatformBackend { get; init; }
    public Action<Exception>? Diagnostic { get; init; }
    /// <summary>
    /// Explicit guarantee that an EXCLUSIVE swapchain is rendered and presented by the same queue
    /// family. Without this, exclusive swapchains are accepted only on a single-family device.
    /// </summary>
    public bool AssumeExclusiveImageOwnedByPresentQueue { get; init; }
}

/// <summary>
/// ImGui4NET Vulkan overlay for a graphics-capable present queue. It loads existing image contents,
/// returns them to PRESENT_SRC_KHR, and chains the application's binary present semaphores.
/// Device/queue external synchronization remains the embedding application's responsibility.
/// </summary>
public sealed unsafe class VulkanImGuiOverlayRenderer : IVulkanOverlayRenderer, IDisposable
{
    private readonly VulkanImGuiOptions _options;
    private readonly Dictionary<(nint Device, ulong Swapchain), Session> _sessions = [];
    private bool _disposed;

    public VulkanImGuiOverlayRenderer(VulkanImGuiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Draw);
        _options = options;
    }

    public bool TryRender(in VulkanPresentFrame frame, out ulong completionSemaphore)
    {
        completionSemaphore = 0;
        var sc = frame.Swapchain;
        if (sc.Instance == 0 || sc.PhysicalDevice == 0 || sc.Device == 0 || frame.Queue.Handle == 0 ||
            (frame.Queue.Flags & 1) == 0 || sc.Images.Count < 2 || frame.ImageIndex >= sc.Images.Count ||
            sc.MinImageCount < 2 || sc.Width == 0 || sc.Height == 0 || sc.ImageArrayLayers != 1 || sc.Flags != 0 ||
            (sc.ImageUsage & (uint)ImageUsageFlags.ColorAttachmentBit) == 0 ||
            (sc.SharingMode == (uint)SharingMode.Concurrent && !sc.QueueFamilyIndices.Contains(frame.Queue.FamilyIndex)) ||
            (sc.SharingMode == (uint)SharingMode.Exclusive && !_options.AssumeExclusiveImageOwnedByPresentQueue &&
             (sc.GraphicsQueueFamilies.Count != 1 || sc.GraphicsQueueFamilies[0] != frame.Queue.FamilyIndex))) return false;
        lock (ImGuiFrameSink.ImGuiGate)
        {
            if (_disposed) return false;
            var previous = Gui.GetCurrentContext();
            try
            {
                var key = (sc.Device, sc.Handle);
                if (_sessions.TryGetValue(key, out var old) && !old.Matches(frame))
                {
                    // Swapchain generations and queue families must be retired explicitly.
                    // Never silently destroy resources on a device which may still be in use.
                    return false;
                }
                if (old is null)
                {
                    old = new Session(frame, _options);
                    _sessions.Add(key, old);
                }
                return old.Render(frame, _options.Draw, out completionSemaphore);
            }
            catch (Exception error) { Report(error); return false; }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    public void Release(VulkanSwapchainInfo swapchain)
    {
        lock (ImGuiFrameSink.ImGuiGate)
        {
            var key = (swapchain.Device, swapchain.Handle);
            if (!_sessions.TryGetValue(key, out var session)) return;
            var previous = Gui.GetCurrentContext();
            if (previous == session.Context) previous = null;
            try { session.Dispose(); _sessions.Remove(key); }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    public bool SendInput(nint device, ulong swapchain, ImGuiInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (ImGuiFrameSink.ImGuiGate)
        {
            if (_disposed || !_sessions.TryGetValue((device, swapchain), out var session)) return false;
            var previous = Gui.GetCurrentContext();
            try { Gui.SetCurrentContext(session.Context); action(Gui.GetIO()); return true; }
            finally { Gui.SetCurrentContext(previous); }
        }
    }

    public void Dispose()
    {
        lock (ImGuiFrameSink.ImGuiGate)
        {
            if (_disposed) return;
            if (_sessions.Count != 0)
                throw new InvalidOperationException("Retire Vulkan surfaces via hook disposal or Release after externally synchronized vkDeviceWaitIdle before disposing the renderer.");
            _disposed = true;
        }
    }

    private void Report(Exception error) { try { _options.Diagnostic?.Invoke(error); } catch { } }

    private sealed class Session : IDisposable
    {
        [ThreadStatic] private static Result _backendError;
        internal ImGuiContext* Context;
        private readonly Vk _vk;
        private readonly Device _device;
        private readonly VulkanPresentFrame _initial;
        private readonly Queue _queue;
        private CommandPool _pool;
        private CommandBuffer _command;
        private Fence _fence;
        private bool _submitted;
        private RenderPass _pass;
        private readonly ImageView[] _views;
        private readonly Framebuffer[] _framebuffers;
        private readonly Semaphore[] _completed;
        private IImGuiPlatformBackend? _platform;
        private bool _initialized;
        private bool _faulted;
        private long _last = Stopwatch.GetTimestamp();

        internal Session(in VulkanPresentFrame frame, VulkanImGuiOptions options)
        {
            _initial = frame;
            var sc = frame.Swapchain;
            _device = new Device(sc.Device);
            _queue = new Queue(frame.Queue.Handle);
            _vk = Vk.GetApi();
            _vk.CurrentInstance = new Instance(sc.Instance);
            _vk.CurrentDevice = _device;
            _views = new ImageView[sc.Images.Count];
            _framebuffers = new Framebuffer[sc.Images.Count];
            _completed = new Semaphore[sc.Images.Count];
            Context = Gui.CreateContext();
            try
            {
                if (Context == null) throw new InvalidOperationException("ImGui.CreateContext returned null.");
                Gui.SetCurrentContext(Context);
                Gui.GetIO()->IniFilename = null;
                Gui.StyleColorsDark();
                _platform = options.CreatePlatformBackend?.Invoke(frame);
                _platform?.Initialize();
                CreateResources(frame);
                var info = new InitInfo
                {
                    ApiVersion = Vk.Version10,
                    Instance = (Instance*)sc.Instance,
                    PhysicalDevice = (PhysicalDevice*)sc.PhysicalDevice,
                    Device = (Device*)sc.Device,
                    Queue = (Queue*)frame.Queue.Handle,
                    QueueFamily = frame.Queue.FamilyIndex,
                    DescriptorPoolSize = 128,
                    MinImageCount = sc.MinImageCount,
                    ImageCount = (uint)sc.Images.Count,
                    PipelineInfoMain = new PipelineInfo
                    {
                        RenderPass = (RenderPass*)_pass.Handle,
                        MSAASamples = SampleCountFlags.Count1Bit,
                        SwapChainImageUsage = sc.ImageUsage
                    },
                    CheckVkResultFn = &SaveBackendError
                };
                _backendError = Result.Success;
                _initialized = ImGui_ImplVulkan.Init(&info) != 0;
                Check(_backendError, "ImGui Vulkan initialization");
                if (!_initialized) throw new InvalidOperationException("ImGui Vulkan backend initialization failed.");
            }
            catch { Dispose(); throw; }
        }

        internal bool Matches(in VulkanPresentFrame frame) =>
            _initial.Swapchain.Generation == frame.Swapchain.Generation &&
            _initial.Queue.Handle == frame.Queue.Handle && _initial.Queue.FamilyIndex == frame.Queue.FamilyIndex;

        private void CreateResources(in VulkanPresentFrame frame)
        {
            var sc = frame.Swapchain;
            var attachment = new AttachmentDescription
            {
                Format = (Format)sc.Format, Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store,
                StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare,
                InitialLayout = ImageLayout.PresentSrcKhr, FinalLayout = ImageLayout.PresentSrcKhr
            };
            var color = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
            var subpass = new SubpassDescription
            {
                PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &color
            };
            SubpassDependency* dependencies = stackalloc SubpassDependency[2];
            dependencies[0] = new SubpassDependency
            {
                SrcSubpass = Vk.SubpassExternal, DstSubpass = 0,
                SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
                DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
                DstAccessMask = AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit
            };
            dependencies[1] = new SubpassDependency
            {
                SrcSubpass = 0, DstSubpass = Vk.SubpassExternal,
                SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
                DstStageMask = PipelineStageFlags.BottomOfPipeBit,
                SrcAccessMask = AccessFlags.ColorAttachmentWriteBit
            };
            var passInfo = new RenderPassCreateInfo
            {
                SType = StructureType.RenderPassCreateInfo,
                AttachmentCount = 1, PAttachments = &attachment, SubpassCount = 1, PSubpasses = &subpass,
                DependencyCount = 2, PDependencies = dependencies
            };
            Check(_vk.CreateRenderPass(_device, &passInfo, null, out _pass), "vkCreateRenderPass");
            for (int i = 0; i < _views.Length; i++)
            {
                var viewInfo = new ImageViewCreateInfo
                {
                    SType = StructureType.ImageViewCreateInfo,
                    Image = new Image(sc.Images[i]), ViewType = ImageViewType.Type2D, Format = (Format)sc.Format,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1)
                };
                Check(_vk.CreateImageView(_device, &viewInfo, null, out _views[i]), "vkCreateImageView");
                var view = _views[i];
                var framebuffer = new FramebufferCreateInfo
                {
                    SType = StructureType.FramebufferCreateInfo, RenderPass = _pass, AttachmentCount = 1,
                    PAttachments = &view, Width = sc.Width, Height = sc.Height, Layers = 1
                };
                Check(_vk.CreateFramebuffer(_device, &framebuffer, null, out _framebuffers[i]), "vkCreateFramebuffer");
                var semaphore = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
                Check(_vk.CreateSemaphore(_device, &semaphore, null, out _completed[i]), "vkCreateSemaphore");
            }
            var pool = new CommandPoolCreateInfo
            {
                SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = frame.Queue.FamilyIndex,
                Flags = CommandPoolCreateFlags.ResetCommandBufferBit
            };
            Check(_vk.CreateCommandPool(_device, &pool, null, out _pool), "vkCreateCommandPool");
            var allocate = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo, CommandPool = _pool,
                Level = CommandBufferLevel.Primary, CommandBufferCount = 1
            };
            Check(_vk.AllocateCommandBuffers(_device, &allocate, out _command), "vkAllocateCommandBuffers");
            var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(_vk.CreateFence(_device, &fence, null, out _fence), "vkCreateFence");
        }

        internal bool Render(in VulkanPresentFrame frame, Action<VulkanPresentFrame> draw, out ulong completionSemaphore)
        {
            completionSemaphore = 0;
            if (_faulted) return false;
            Gui.SetCurrentContext(Context);
            if (_submitted)
            {
                var fence = _fence;
                Check(_vk.WaitForFences(_device, 1, &fence, true, 10_000_000_000), "vkWaitForFences");
                _submitted = false;
            }
            var io = Gui.GetIO();
            long now = Stopwatch.GetTimestamp();
            io->DeltaTime = (float)Math.Clamp(Stopwatch.GetElapsedTime(_last, now).TotalSeconds, 0.000001, 0.1);
            _last = now;
            io->DisplaySize = new ImVec2 { x = frame.Swapchain.Width, y = frame.Swapchain.Height };
            io->DisplayFramebufferScale = new ImVec2 { x = 1, y = 1 };
            _backendError = Result.Success;
            ImGui_ImplVulkan.NewFrame();
            Check(_backendError, "ImGui Vulkan NewFrame");
            _platform?.NewFrame(new GraphicsFrame(new GraphicsSurface(GraphicsApi.Vulkan, (nint)frame.Swapchain.Handle),
                frame.Swapchain.Device, 0, 0, frame.Queue.Handle, (int)frame.Swapchain.Width, (int)frame.Swapchain.Height, frame.Swapchain.Generation));
            Gui.NewFrame();
            try { draw(frame); }
            catch { Gui.EndFrame(); throw; }
            Gui.Render();
            Check(_vk.ResetCommandPool(_device, _pool, 0), "vkResetCommandPool");
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
            Check(_vk.BeginCommandBuffer(_command, &begin), "vkBeginCommandBuffer");
            var pass = new RenderPassBeginInfo
            {
                SType = StructureType.RenderPassBeginInfo, RenderPass = _pass,
                Framebuffer = _framebuffers[frame.ImageIndex],
                RenderArea = new Rect2D(default, new Extent2D(frame.Swapchain.Width, frame.Swapchain.Height))
            };
            _vk.CmdBeginRenderPass(_command, &pass, SubpassContents.Inline);
            _backendError = Result.Success;
            ImGui_ImplVulkan.RenderDrawData(Gui.GetDrawData(), (CommandBuffer*)_command.Handle);
            _vk.CmdEndRenderPass(_command);
            Check(_backendError, "ImGui Vulkan RenderDrawData");
            Check(_vk.EndCommandBuffer(_command), "vkEndCommandBuffer");
            var waits = frame.WaitSemaphores.Select(x => new Semaphore(x)).ToArray();
            var stages = Enumerable.Repeat(PipelineStageFlags.ColorAttachmentOutputBit, waits.Length).ToArray();
            var command = _command;
            var signal = _completed[frame.ImageIndex];
            var submissionFence = _fence;
            fixed (Semaphore* waitPtr = waits)
            fixed (PipelineStageFlags* stagePtr = stages)
            {
                var submit = new SubmitInfo
                {
                    SType = StructureType.SubmitInfo, WaitSemaphoreCount = (uint)waits.Length,
                    PWaitSemaphores = waitPtr, PWaitDstStageMask = stagePtr,
                    CommandBufferCount = 1, PCommandBuffers = &command,
                    SignalSemaphoreCount = 1, PSignalSemaphores = &signal
                };
                Check(_vk.ResetFences(_device, 1, &submissionFence), "vkResetFences");
                Result result = _vk.QueueSubmit(_queue, 1, &submit, submissionFence);
                if (result != Result.Success)
                {
                    _faulted = true;
                    Check(result, "vkQueueSubmit");
                    return false;
                }
            }
            // No managed work which can throw follows a successful submission.
            _submitted = true;
            completionSemaphore = signal.Handle;
            return true;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void SaveBackendError(Result result)
        { if ((int)result < 0 && _backendError == Result.Success) _backendError = result; }

        private static void Check(Result result, string operation)
        { if (result != Result.Success) throw new InvalidOperationException($"{operation} failed: {result} ({(int)result})."); }

        public void Dispose()
        {
            // Caller guarantees externally synchronized device-idle (including presentation).
            // A render fence alone is insufficient to destroy presentation wait semaphores.
            if (Context != null) Gui.SetCurrentContext(Context);
            if (_initialized) { ImGui_ImplVulkan.Shutdown(); _initialized = false; }
            _platform?.Dispose();
            _platform = null;
            for (int i = 0; i < _views.Length; i++)
            {
                if (_completed[i].Handle != 0) _vk.DestroySemaphore(_device, _completed[i], null);
                if (_framebuffers[i].Handle != 0) _vk.DestroyFramebuffer(_device, _framebuffers[i], null);
                if (_views[i].Handle != 0) _vk.DestroyImageView(_device, _views[i], null);
            }
            if (_pool.Handle != 0) _vk.DestroyCommandPool(_device, _pool, null);
            if (_fence.Handle != 0) _vk.DestroyFence(_device, _fence, null);
            if (_pass.Handle != 0) _vk.DestroyRenderPass(_device, _pass, null);
            if (Context != null) { Gui.DestroyContext(Context); Context = null; }
            _vk.Dispose();
        }
    }
}
