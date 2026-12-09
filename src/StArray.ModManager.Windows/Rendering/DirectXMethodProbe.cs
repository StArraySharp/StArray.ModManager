using System.ComponentModel;
using System.Runtime.InteropServices;

namespace StArray.ModManager.Windows.Rendering;

/// <summary>Creates temporary native devices; all method discovery and COM lifetime code is managed.</summary>
internal sealed unsafe class DirectXMethodProbe : IDisposable
{
    private readonly nint _window;
    internal DirectXMethodProbe()
    {
        _window = WindowsNative.CreateWindowExW(0, "STATIC", "ModManager method probe", 0,
            0, 0, 16, 16, 0, 0, 0, 0);
        if (_window == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal void ProbeD3D11(Action<nint> observe)
    {
        var description = Description(1, 0);
        int result = WindowsNative.D3D11CreateDeviceAndSwapChain(0, 1, 0, 0, 0, 0, 7,
            description, out var chain, out var device, out _, out var context);
        if (result < 0)
        {
            WindowsNative.Release(context); WindowsNative.Release(device); WindowsNative.Release(chain);
            result = WindowsNative.D3D11CreateDeviceAndSwapChain(0, 5, 0, 0, 0, 0, 7,
                description, out chain, out device, out _, out context); // WARP, for headless hardware setups.
        }
        try { Marshal.ThrowExceptionForHR(result); observe(chain); }
        finally { WindowsNative.Release(context); WindowsNative.Release(device); WindowsNative.Release(chain); }
    }

    internal void ProbeD3D12(Action<nint> observeSwapChain, Action<nint> observeQueue)
    {
        Marshal.ThrowExceptionForHR(WindowsNative.D3D12CreateDevice(0, 0xb000, WindowsNative.IidD3D12Device, out var device));
        nint queue = 0, factory = 0, chain = 0;
        try
        {
            var queueDescription = new WindowsNative.CommandQueueDescription();
            var queueId = WindowsNative.IidD3D12CommandQueue;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, WindowsNative.CommandQueueDescription*, Guid*, nint*, int>)
                WindowsNative.Method(device, 8))(device, &queueDescription, &queueId, &queue));
            Marshal.ThrowExceptionForHR(WindowsNative.CreateDXGIFactory1(WindowsNative.IidFactory1, out factory));
            var description = Description(2, 4); // FLIP_DISCARD is required for D3D12.
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, WindowsNative.SwapChainDescription*, nint*, int>)
                WindowsNative.Method(factory, 10))(factory, queue, &description, &chain));
            observeSwapChain(chain);
            observeQueue(queue);
        }
        finally
        {
            WindowsNative.Release(chain); WindowsNative.Release(factory);
            WindowsNative.Release(queue); WindowsNative.Release(device);
        }
    }

    internal static void ProbeFactory(Action<nint> observe)
    {
        Marshal.ThrowExceptionForHR(WindowsNative.CreateDXGIFactory1(WindowsNative.IidFactory1, out var factory));
        try { observe(factory); }
        finally { WindowsNative.Release(factory); }
    }

    private WindowsNative.SwapChainDescription Description(uint count, uint effect) => new()
    {
        BufferDescription = new() { Width = 16, Height = 16, Format = 28 }, // R8G8B8A8_UNORM.
        SampleDescription = new() { Count = 1 }, BufferUsage = 0x20,
        BufferCount = count, OutputWindow = _window, Windowed = 1, SwapEffect = effect
    };
    public void Dispose() => WindowsNative.DestroyWindow(_window);
}
