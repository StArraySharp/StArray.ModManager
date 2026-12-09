using ImGui4NET;
using ImGui4NET.Backend.DirectX11;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;
using StArray.ModManager.Backend.Common.Graphics;

namespace StArray.ModManager.ImGui;

internal sealed unsafe class DirectX11ImGuiRenderer : IImGuiRenderer
{
    private ID3D11DeviceContext* _context;
    private ID3D11RenderTargetView* _target;
    private bool _initialized;

    public DirectX11ImGuiRenderer(in GraphicsFrame frame)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var device = (ID3D11Device*)frame.Device;
        _context = (ID3D11DeviceContext*)frame.Context;
        var swapchain = (IDXGISwapChain*)frame.Surface.Handle;
        if (device == null || _context == null || swapchain == null)
            throw new ArgumentException("DX11 needs a device, immediate context and swapchain.");
        _context->AddRef();
        ID3D11Texture2D* texture = null;
        try
        {
            var iid = ID3D11Texture2D.Guid;
            ThrowIfFailed(swapchain->GetBuffer(0, &iid, (void**)&texture), "IDXGISwapChain.GetBuffer");
            ID3D11RenderTargetView* target = null;
            ThrowIfFailed(device->CreateRenderTargetView((ID3D11Resource*)texture, null, &target), "ID3D11Device.CreateRenderTargetView");
            _target = target;
            if (ImGui_ImplDirectX11.Init(device, _context) == 0)
                throw new InvalidOperationException("ImGui DX11 backend initialization failed.");
            _initialized = true;
        }
        catch { Dispose(); throw; }
        finally { if (texture != null) texture->Release(); }
    }

    public void NewFrame() => ImGui_ImplDirectX11.NewFrame();

    public void Render(ImDrawData* drawData, in GraphicsFrame frame)
    {
        // The ImGui backend backs up pipeline state, but the target is selected by its caller.
        // Preserve all output-merger RTV slots and DSV, including reference-counted backups.
        ID3D11RenderTargetView** previous = stackalloc ID3D11RenderTargetView*[8];
        ID3D11DepthStencilView* depth = null;
        _context->OMGetRenderTargets(8, previous, &depth);
        var target = _target;
        _context->OMSetRenderTargets(1, &target, null);
        try { ImGui_ImplDirectX11.RenderDrawData(drawData); }
        finally
        {
            _context->OMSetRenderTargets(8, previous, depth);
            for (int i = 0; i < 8; i++) if (previous[i] != null) previous[i]->Release();
            if (depth != null) depth->Release();
        }
    }

    public void Dispose()
    {
        if (_initialized) { ImGui_ImplDirectX11.Shutdown(); _initialized = false; }
        if (_target != null) { _target->Release(); _target = null; }
        if (_context != null) { _context->Release(); _context = null; }
    }

    internal static void ThrowIfFailed(int hr, string operation)
    {
        if (hr < 0) throw new InvalidOperationException($"{operation} failed: HRESULT 0x{hr:X8}.");
    }
}
