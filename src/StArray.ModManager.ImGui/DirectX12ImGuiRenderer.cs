using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGui4NET;
using ImGui4NET.Backend.DirectX12;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using StArray.ModManager.Backend.Common.Graphics;
using static StArray.ModManager.ImGui.DirectX11ImGuiRenderer;

namespace StArray.ModManager.ImGui;

/// <summary>
/// Uses a private command allocator/list/heaps/fence. A conservative GPU wait before each overlay
/// frame makes ImGui texture destruction and allocator reuse safe even with irregular presents.
/// </summary>
internal sealed unsafe class DirectX12ImGuiRenderer : IImGuiRenderer
{
    private ID3D12Device* _device;
    private ID3D12CommandQueue* _queue;
    private ID3D12CommandAllocator* _allocator;
    private ID3D12GraphicsCommandList* _commands;
    private ID3D12DescriptorHeap* _rtvHeap;
    private ID3D12DescriptorHeap* _srvHeap;
    private ID3D12Fence* _fence;
    private nint[] _buffers = [];
    private CpuDescriptorHandle[] _targets = [];
    private readonly EventWaitHandle _fenceEvent = new(false, EventResetMode.AutoReset);
    private ulong _lastFence;
    private bool _unfencedSubmission;
    private bool _initialized;
    private GCHandle _selfHandle;
    private CpuDescriptorHandle _srvCpuBase;
    private GpuDescriptorHandle _srvGpuBase;
    private uint _srvStride;
    private readonly bool[] _descriptors;

    public DirectX12ImGuiRenderer(in GraphicsFrame frame, int descriptorCapacity)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        _descriptors = new bool[descriptorCapacity];
        if (frame.Device == 0 || frame.CommandQueue == 0 || frame.Surface.Handle == 0)
            throw new ArgumentException("DX12 needs a device, swapchain and the swapchain's direct command queue.");
        _device = (ID3D12Device*)frame.Device;
        _queue = (ID3D12CommandQueue*)frame.CommandQueue;
        _device->AddRef();
        _queue->AddRef();
        try
        {
            if (_queue->GetDesc().Type != CommandListType.Direct)
                throw new ArgumentException("DX12 overlay requires the swapchain's direct command queue.");
            SwapChainDesc desc;
            var swapchain = (IDXGISwapChain*)frame.Surface.Handle;
            ThrowIfFailed(swapchain->GetDesc(&desc), "IDXGISwapChain.GetDesc");
            if (desc.BufferCount < 2) throw new NotSupportedException("DX12 overlay needs a flip-model swapchain with at least two buffers.");
            _buffers = new nint[desc.BufferCount];
            _targets = new CpuDescriptorHandle[desc.BufferCount];
            _rtvHeap = CreateHeap(DescriptorHeapType.Rtv, desc.BufferCount, DescriptorHeapFlags.None);
            _srvHeap = CreateHeap(DescriptorHeapType.CbvSrvUav, (uint)descriptorCapacity, DescriptorHeapFlags.ShaderVisible);
            _srvCpuBase = _srvHeap->GetCPUDescriptorHandleForHeapStart();
            _srvGpuBase = _srvHeap->GetGPUDescriptorHandleForHeapStart();
            _srvStride = _device->GetDescriptorHandleIncrementSize(DescriptorHeapType.CbvSrvUav);
            uint rtvStride = _device->GetDescriptorHandleIncrementSize(DescriptorHeapType.Rtv);
            var rtvBase = _rtvHeap->GetCPUDescriptorHandleForHeapStart();
            for (uint i = 0; i < desc.BufferCount; i++)
            {
                var bufferIid = ID3D12Resource.Guid;
                ID3D12Resource* buffer = null;
                ThrowIfFailed(swapchain->GetBuffer(i, &bufferIid, (void**)&buffer), "IDXGISwapChain.GetBuffer");
                _buffers[i] = (nint)buffer;
                _targets[i] = new CpuDescriptorHandle { Ptr = rtvBase.Ptr + i * rtvStride };
                _device->CreateRenderTargetView(buffer, null, _targets[i]);
            }
            var allocatorIid = ID3D12CommandAllocator.Guid;
            ID3D12CommandAllocator* allocator = null;
            ThrowIfFailed(_device->CreateCommandAllocator(CommandListType.Direct, &allocatorIid, (void**)&allocator), "ID3D12Device.CreateCommandAllocator");
            _allocator = allocator;
            var commandIid = ID3D12GraphicsCommandList.Guid;
            ID3D12GraphicsCommandList* commands = null;
            ThrowIfFailed(_device->CreateCommandList(0, CommandListType.Direct, _allocator, null, &commandIid, (void**)&commands), "ID3D12Device.CreateCommandList");
            _commands = commands;
            ThrowIfFailed(_commands->Close(), "ID3D12GraphicsCommandList.Close");
            var fenceIid = ID3D12Fence.Guid;
            ID3D12Fence* fence = null;
            ThrowIfFailed(_device->CreateFence(0, FenceFlags.None, &fenceIid, (void**)&fence), "ID3D12Device.CreateFence");
            _fence = fence;
            _selfHandle = GCHandle.Alloc(this);
            var info = new InitInfo
            {
                Device = _device,
                CommandQueue = _queue,
                NumFramesInFlight = 1, // WaitGpu completes all previous overlay work before NewFrame.
                RTVFormat = desc.BufferDesc.Format,
                DSVFormat = Format.FormatUnknown,
                UserData = (void*)GCHandle.ToIntPtr(_selfHandle),
                SrvDescriptorHeap = _srvHeap,
                SrvDescriptorAllocFn = &AllocateDescriptor,
                SrvDescriptorFreeFn = &FreeDescriptor
            };
            if (ImGui_ImplDirectX12.Init(&info) == 0)
                throw new InvalidOperationException("ImGui DX12 backend initialization failed.");
            _initialized = true;
        }
        catch { Dispose(); throw; }
    }

    private ID3D12DescriptorHeap* CreateHeap(DescriptorHeapType type, uint count, DescriptorHeapFlags flags)
    {
        var desc = new DescriptorHeapDesc { Type = type, NumDescriptors = count, Flags = flags };
        var iid = ID3D12DescriptorHeap.Guid;
        ID3D12DescriptorHeap* heap = null;
        ThrowIfFailed(_device->CreateDescriptorHeap(&desc, &iid, (void**)&heap), "ID3D12Device.CreateDescriptorHeap");
        return heap;
    }

    public void NewFrame()
    {
        WaitGpu();
        ThrowIfFailed(_device->GetDeviceRemovedReason(), "ID3D12Device.GetDeviceRemovedReason");
        ImGui_ImplDirectX12.NewFrame();
    }

    public void Render(ImDrawData* drawData, in GraphicsFrame frame)
    {
        var swapchainIid = IDXGISwapChain3.Guid;
        IDXGISwapChain3* swapchain = null;
        ThrowIfFailed(((IDXGISwapChain*)frame.Surface.Handle)->QueryInterface(&swapchainIid, (void**)&swapchain), "IDXGISwapChain3.QueryInterface");
        uint index;
        try { index = swapchain->GetCurrentBackBufferIndex(); }
        finally { swapchain->Release(); }
        if (index >= _buffers.Length) throw new InvalidOperationException("Swapchain buffer count changed without releasing the overlay.");
        ThrowIfFailed(_allocator->Reset(), "ID3D12CommandAllocator.Reset");
        ThrowIfFailed(_commands->Reset(_allocator, null), "ID3D12GraphicsCommandList.Reset");
        var resource = (ID3D12Resource*)_buffers[index];
        var transition = new ResourceBarrier
        {
            Type = ResourceBarrierType.Transition,
            Transition = new ResourceTransitionBarrier
            {
                PResource = resource,
                Subresource = uint.MaxValue,
                StateBefore = ResourceStates.Present,
                StateAfter = ResourceStates.RenderTarget
            }
        };
        _commands->ResourceBarrier(1, &transition);
        var target = _targets[index];
        _commands->OMSetRenderTargets(1, &target, false, null);
        var heap = _srvHeap;
        _commands->SetDescriptorHeaps(1, &heap);
        ImGui_ImplDirectX12.RenderDrawData(drawData, _commands);
        transition.Transition.StateBefore = ResourceStates.RenderTarget;
        transition.Transition.StateAfter = ResourceStates.Present;
        _commands->ResourceBarrier(1, &transition);
        ThrowIfFailed(_commands->Close(), "ID3D12GraphicsCommandList.Close");
        var list = (ID3D12CommandList*)_commands;
        _queue->ExecuteCommandLists(1, &list);
        _unfencedSubmission = true;
        SignalSubmittedWork();
    }

    private void SignalSubmittedWork()
    {
        ulong next = _lastFence + 1;
        ThrowIfFailed(_queue->Signal(_fence, next), "ID3D12CommandQueue.Signal");
        _lastFence = next;
        _unfencedSubmission = false;
    }

    private void WaitGpu()
    {
        if (_queue == null || _fence == null) return;
        // A removed device cannot execute pending work; its resources can be released.
        if (_device->GetDeviceRemovedReason() < 0) return;
        if (_unfencedSubmission) SignalSubmittedWork();
        if (_lastFence == 0 || _fence->GetCompletedValue() >= _lastFence) return;
        ThrowIfFailed(_fence->SetEventOnCompletion(_lastFence, (void*)_fenceEvent.SafeWaitHandle.DangerousGetHandle()), "ID3D12Fence.SetEventOnCompletion");
        long start = Stopwatch.GetTimestamp();
        while (!_fenceEvent.WaitOne(100))
        {
            if (_device->GetDeviceRemovedReason() < 0) return;
            // Retain all resources on failure. Resize must be aborted/retried, never continue
            // using released descriptors or buffers which may still be referenced by the GPU.
            if (Stopwatch.GetElapsedTime(start).TotalSeconds >= 10)
                throw new TimeoutException("Timed out waiting for DX12 overlay GPU work; resources remain owned and resize must be retried.");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AllocateDescriptor(InitInfo* info, CpuDescriptorHandle* cpu, GpuDescriptorHandle* gpu)
    {
        *cpu = default;
        *gpu = default;
        var self = (DirectX12ImGuiRenderer)GCHandle.FromIntPtr((nint)info->UserData).Target!;
        for (int i = 0; i < self._descriptors.Length; i++)
        {
            if (self._descriptors[i]) continue;
            self._descriptors[i] = true;
            cpu->Ptr = self._srvCpuBase.Ptr + (nuint)i * self._srvStride;
            gpu->Ptr = self._srvGpuBase.Ptr + (ulong)i * self._srvStride;
            return;
        }
        // The native callback ABI has no failure result. A bounded, sufficiently sized heap is
        // part of the integration contract; zero handles expose exhaustion instead of aliasing.
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FreeDescriptor(InitInfo* info, CpuDescriptorHandle cpu, GpuDescriptorHandle gpu)
    {
        var self = (DirectX12ImGuiRenderer)GCHandle.FromIntPtr((nint)info->UserData).Target!;
        if (self._srvStride == 0 || cpu.Ptr < self._srvCpuBase.Ptr) return;
        nuint index = (cpu.Ptr - self._srvCpuBase.Ptr) / self._srvStride;
        if (index < (nuint)self._descriptors.Length) self._descriptors[(int)index] = false;
    }

    public void Dispose()
    {
        WaitGpu(); // may throw while retaining all state for a later retry
        if (_initialized) { ImGui_ImplDirectX12.Shutdown(); _initialized = false; }
        if (_selfHandle.IsAllocated) _selfHandle.Free();
        if (_commands != null) { _commands->Release(); _commands = null; }
        if (_allocator != null) { _allocator->Release(); _allocator = null; }
        foreach (nint buffer in _buffers) if (buffer != 0) ((ID3D12Resource*)buffer)->Release();
        _buffers = [];
        if (_srvHeap != null) { _srvHeap->Release(); _srvHeap = null; }
        if (_rtvHeap != null) { _rtvHeap->Release(); _rtvHeap = null; }
        if (_fence != null) { _fence->Release(); _fence = null; }
        if (_queue != null) { _queue->Release(); _queue = null; }
        if (_device != null) { _device->Release(); _device = null; }
        _fenceEvent.Dispose();
    }
}
