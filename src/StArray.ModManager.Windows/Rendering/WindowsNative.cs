using System.Runtime.InteropServices;

namespace StArray.ModManager.Windows.Rendering;

internal static unsafe class WindowsNative
{
    internal const uint DxgiPresentTest = 1;
    internal const int InvalidCall = unchecked((int)0x887A0001);
    internal const int DeviceRemoved = unchecked((int)0x887A0005);
    internal const int DeviceReset = unchecked((int)0x887A0007);
    internal static readonly Guid IidD3D11Device = new("db6f6ddb-ac77-4e88-8253-819df9bbf140");
    internal static readonly Guid IidD3D12Device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    internal static readonly Guid IidD3D12CommandQueue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    internal static readonly Guid IidSwapChain1 = new("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
    internal static readonly Guid IidSwapChain3 = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    internal static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    internal static readonly Guid IidFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");

    internal static nint Method(nint instance, int slot) => (*(nint**)instance)[slot];
    internal static int QueryInterface(nint instance, in Guid iid, out nint result)
    {
        fixed (Guid* id = &iid)
        fixed (nint* output = &result)
            return ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(instance, 0))(instance, id, output);
    }
    internal static uint AddRef(nint instance) => ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 1))(instance);
    internal static uint Release(nint instance) => instance == 0 ? 0 : ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 2))(instance);
    internal static int GetDevice(nint child, in Guid iid, out nint device)
    {
        fixed (Guid* id = &iid)
        fixed (nint* result = &device)
            return ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(child, 7))(child, id, result);
    }
    internal static int GetSwapChainDescription(nint swapChain, out SwapChainDescription description)
    {
        fixed (SwapChainDescription* result = &description)
            return ((delegate* unmanaged[Stdcall]<nint, SwapChainDescription*, int>)Method(swapChain, 12))(swapChain, result);
    }
    internal static nint GetImmediateContext(nint device)
    {
        nint context = 0;
        ((delegate* unmanaged[Stdcall]<nint, nint*, void>)Method(device, 40))(device, &context);
        return context;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Rational { internal uint Numerator, Denominator; }
    [StructLayout(LayoutKind.Sequential)] internal struct ModeDescription
    {
        internal uint Width, Height;
        internal Rational RefreshRate;
        internal uint Format, ScanlineOrdering, Scaling;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct SampleDescription { internal uint Count, Quality; }
    [StructLayout(LayoutKind.Sequential)] internal struct SwapChainDescription
    {
        internal ModeDescription BufferDescription;
        internal SampleDescription SampleDescription;
        internal uint BufferUsage, BufferCount;
        internal nint OutputWindow;
        internal int Windowed;
        internal uint SwapEffect, Flags;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandQueueDescription
    {
        internal int Type, Priority;
        internal uint Flags, NodeMask;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct PresentParameters
    {
        internal uint DirtyRectsCount;
        internal nint DirtyRects, ScrollRect, ScrollOffset;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] internal static extern nint WindowFromDC(nint dc);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("opengl32.dll")] internal static extern nint wglGetCurrentContext();
    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] internal static extern nint wglGetProcAddress(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandleW(string module);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] internal static extern nint GetProcAddress(nint module, string name);
    [DllImport("d3d11.dll", CallingConvention = CallingConvention.Winapi)]
    internal static extern int D3D11CreateDeviceAndSwapChain(nint adapter, int driverType, nint software, uint flags,
        nint featureLevels, uint featureLevelCount, uint sdkVersion, in SwapChainDescription description,
        out nint swapChain, out nint device, out int featureLevel, out nint immediateContext);
    [DllImport("d3d12.dll", CallingConvention = CallingConvention.Winapi)]
    internal static extern int D3D12CreateDevice(nint adapter, uint minimumFeatureLevel, in Guid iid, out nint device);
    [DllImport("dxgi.dll", CallingConvention = CallingConvention.Winapi)]
    internal static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
}
