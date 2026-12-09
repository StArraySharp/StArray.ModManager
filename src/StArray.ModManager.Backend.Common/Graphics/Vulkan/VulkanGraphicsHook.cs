using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Backend.Common.Graphics.Vulkan;

/// <summary>
/// Linux/Android Vulkan loader interception. Installs both exports and proc-address redirection;
/// install before instance/device creation to observe the entire dispatch and swapchain lifetime.
/// Without a specialized renderer, presentation is observed and passed through unchanged.
/// </summary>
public sealed unsafe class VulkanGraphicsHook : IDisposable, IQuiescentResource
{
    private readonly object _gate = new();
    private readonly INativeHookFactory _factory;
    private IVulkanOverlayRenderer? _renderer;
    private Action<Exception>? _diagnostic;
    private readonly Func<string, nint> _resolveExport;
    private readonly Dictionary<string, Delegate> _detours = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _exports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, nint> _exportTargets = new(StringComparer.Ordinal);
    private readonly Dictionary<(nint Dispatch, string Name), nint> _resolved = new();
    private readonly List<IDisposable> _installed = new();
    private readonly List<Action> _disableHooks = new();
    private readonly Dictionary<nint, nint> _physicalInstances = new();
    private readonly Dictionary<nint, DeviceState> _devices = new();
    private readonly Dictionary<nint, VulkanQueueInfo> _queues = new();
    private readonly Dictionary<(nint Device, ulong Handle), VulkanSwapchainInfo> _swapchains = new();
    private long _generation;
    private bool _enabled;
    private bool _disposed;
    private bool _suspended;
    private Exception? _nativeDestroyFailure;
    [ThreadStatic] private static bool _presenting;

    private sealed record DeviceState(nint PhysicalDevice, nint Instance, IReadOnlyDictionary<uint, uint> QueueFlags, bool DeviceGroup);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetProc(nint dispatch, byte* name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateInstance(nint info, nint allocator, nint* instance);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EnumeratePhysicalDevices(nint instance, uint* count, nint* devices);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyInstance(nint instance, nint allocator);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateDevice(nint physical, nint info, nint allocator, nint* device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyDevice(nint device, nint allocator);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void GetQueue(nint device, uint family, uint index, nint* queue);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void GetQueue2(nint device, QueueInfo2* info, nint* queue);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void GetQueueProperties(nint physical, uint* count, QueueProperties* properties);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateSwapchain(nint device, SwapchainCreateInfo* info, nint allocator, ulong* swapchain);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroySwapchain(nint device, ulong swapchain, nint allocator);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSwapchainImages(nint device, ulong swapchain, uint* count, ulong* images);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int QueuePresent(nint queue, PresentInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceWaitIdle(nint device);

    [StructLayout(LayoutKind.Sequential)] private struct QueueInfo2
    { public uint Type; public nint Next; public uint Flags; public uint Family; public uint Index; }
    [StructLayout(LayoutKind.Sequential)] private struct StructureHeader
    { public uint Type; public nint Next; }
    [StructLayout(LayoutKind.Sequential)] private struct QueueProperties
    { public uint Flags, Count, TimestampBits, GranularityWidth, GranularityHeight, GranularityDepth; }
    [StructLayout(LayoutKind.Sequential)] private struct SwapchainCreateInfo
    {
        public uint Type; public nint Next; public uint Flags; public ulong Surface;
        public uint MinImageCount, Format, ColorSpace, Width, Height, Layers, Usage, SharingMode, QueueFamilyCount;
        public uint* QueueFamilies; public uint Transform, CompositeAlpha, PresentMode, Clipped; public ulong OldSwapchain;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PresentInfo
    {
        public uint Type; public nint Next; public uint WaitCount; public ulong* Waits;
        public uint SwapchainCount; public ulong* Swapchains; public uint* ImageIndices; public int* Results;
    }

    public VulkanGraphicsHook(INativeHookFactory factory, IVulkanOverlayRenderer? renderer = null,
        string libraryPath = "libvulkan.so.1", Action<Exception>? diagnostic = null)
        : this(factory, LoadExports(libraryPath), renderer, diagnostic)
    { }

    /// <summary>
    /// Uses a caller-owned Vulkan loader. The resolver and every returned address must remain
    /// valid for the process lifetime because applications may cache proc-address callbacks.
    /// </summary>
    public VulkanGraphicsHook(INativeHookFactory factory, Func<string, nint> resolveExport,
        IVulkanOverlayRenderer? renderer = null, Action<Exception>? diagnostic = null)
    {
        _factory = factory;
        _renderer = renderer;
        _diagnostic = diagnostic;
        _resolveExport = resolveExport ?? throw new ArgumentNullException(nameof(resolveExport));
        _detours.Add("vkGetInstanceProcAddr", new GetProc(OnGetInstanceProcAddr));
        _detours.Add("vkGetDeviceProcAddr", new GetProc(OnGetDeviceProcAddr));
        _detours.Add("vkCreateInstance", new CreateInstance(OnCreateInstance));
        _detours.Add("vkDestroyInstance", new DestroyInstance(OnDestroyInstance));
        _detours.Add("vkEnumeratePhysicalDevices", new EnumeratePhysicalDevices(OnEnumeratePhysicalDevices));
        _detours.Add("vkCreateDevice", new CreateDevice(OnCreateDevice));
        _detours.Add("vkDestroyDevice", new DestroyDevice(OnDestroyDevice));
        _detours.Add("vkGetDeviceQueue", new GetQueue(OnGetDeviceQueue));
        _detours.Add("vkGetDeviceQueue2", new GetQueue2(OnGetDeviceQueue2));
        _detours.Add("vkCreateSwapchainKHR", new CreateSwapchain(OnCreateSwapchain));
        _detours.Add("vkDestroySwapchainKHR", new DestroySwapchain(OnDestroySwapchain));
        _detours.Add("vkGetSwapchainImagesKHR", new GetSwapchainImages(OnGetSwapchainImages));
        _detours.Add("vkQueuePresentKHR", new QueuePresent(OnQueuePresent));
    }

    private static Func<string, nint> LoadExports(string path)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
            throw new PlatformNotSupportedException("This Vulkan adapter uses the Linux/Android Vulkan ABI.");
        nint library = NativeLibrary.Load(path);
        return name => NativeLibrary.TryGetExport(library, name, out nint address) ? address : 0;
    }

    public bool HasRenderer => _renderer is not null;

    public IReadOnlyList<VulkanSwapchainInfo> GetSwapchains()
    { lock (_gate) return _swapchains.Values.ToArray(); }

    public void Enable()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_enabled) return;
            try
            {
                // Holders are published before native patches become callable.
                Add("vkGetInstanceProcAddr", (GetProc)_detours["vkGetInstanceProcAddr"]);
                Add("vkGetDeviceProcAddr", (GetProc)_detours["vkGetDeviceProcAddr"]);
                Add("vkCreateInstance", (CreateInstance)_detours["vkCreateInstance"]);
                Add("vkEnumeratePhysicalDevices", (EnumeratePhysicalDevices)_detours["vkEnumeratePhysicalDevices"]);
                Add("vkDestroyInstance", (DestroyInstance)_detours["vkDestroyInstance"]);
                Add("vkCreateDevice", (CreateDevice)_detours["vkCreateDevice"]);
                Add("vkDestroyDevice", (DestroyDevice)_detours["vkDestroyDevice"]);
                Add("vkGetDeviceQueue", (GetQueue)_detours["vkGetDeviceQueue"]);
                Add("vkGetDeviceQueue2", (GetQueue2)_detours["vkGetDeviceQueue2"], required: false);
                Add("vkCreateSwapchainKHR", (CreateSwapchain)_detours["vkCreateSwapchainKHR"]);
                Add("vkDestroySwapchainKHR", (DestroySwapchain)_detours["vkDestroySwapchainKHR"]);
                Add("vkGetSwapchainImagesKHR", (GetSwapchainImages)_detours["vkGetSwapchainImagesKHR"]);
                Add("vkQueuePresentKHR", (QueuePresent)_detours["vkQueuePresentKHR"]);
                _enabled = true;
            }
            catch { Dispose(); throw; }
        }
    }

    private void Add<T>(string name, T detour, bool required = true) where T : Delegate
    {
        nint address = _resolveExport(name);
        if (address == 0)
        {
            if (required) throw new EntryPointNotFoundException(name);
            return;
        }
        var hook = _factory.Create(address, detour);
        _exports.Add(name, hook);
        _exportTargets.Add(name, address);
        _installed.Add(hook);
        _disableHooks.Add(hook.Disable);
        hook.Enable();
    }

    private T Original<T>(nint dispatch, string name) where T : Delegate
    {
        lock (_gate)
        {
            if (_resolved.TryGetValue((dispatch, name), out nint address))
            {
                if (_exportTargets.TryGetValue(name, out nint export) && address == export)
                    return ((INativeHook<T>)_exports[name]).Original;
                return Marshal.GetDelegateForFunctionPointer<T>(address);
            }
            if (_exports.TryGetValue(name, out object? installed)) return ((INativeHook<T>)installed).Original;
            nint fallback = _resolveExport(name);
            if (fallback == 0) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer<T>(fallback);
        }
    }

    private nint Redirect(nint dispatch, byte* name, bool device)
    {
        string resolver = device ? "vkGetDeviceProcAddr" : "vkGetInstanceProcAddr";
        nint address = ((INativeHook<GetProc>)_exports[resolver]).Original(dispatch, name);
        try
        {
            string? text = Marshal.PtrToStringUTF8((nint)name);
            if (address == 0 || text is null) return address;
            lock (_gate)
            {
                _resolved[(dispatch, text)] = address;
                if (!_disposed && _detours.TryGetValue(text, out var replacement))
                    return Marshal.GetFunctionPointerForDelegate(replacement);
            }
        }
        catch (Exception error) { Report(error); }
        return address;
    }

    private nint OnGetInstanceProcAddr(nint instance, byte* name) => Redirect(instance, name, false);
    private nint OnGetDeviceProcAddr(nint device, byte* name) => Redirect(device, name, true);

    private int OnCreateInstance(nint info, nint allocator, nint* instance) =>
        Original<CreateInstance>(0, "vkCreateInstance")(info, allocator, instance);

    private int OnEnumeratePhysicalDevices(nint instance, uint* count, nint* physicalDevices)
    {
        int result = Original<EnumeratePhysicalDevices>(instance, "vkEnumeratePhysicalDevices")(instance, count, physicalDevices);
        if (result is 0 or 5 && physicalDevices != null && count != null)
        {
            try { lock (_gate) for (uint i = 0; i < *count; i++) _physicalInstances[physicalDevices[i]] = instance; }
            catch (Exception error) { Report(error); }
        }
        return result;
    }

    private void OnDestroyInstance(nint instance, nint allocator)
    {
        var original = Original<DestroyInstance>(instance, "vkDestroyInstance");
        lock (_gate)
        {
            foreach (nint physical in _physicalInstances.Where(p => p.Value == instance).Select(p => p.Key).ToArray())
                _physicalInstances.Remove(physical);
            RemoveDispatch(instance);
        }
        original(instance, allocator);
    }

    private int OnCreateDevice(nint physical, nint info, nint allocator, nint* device)
    {
        nint instance;
        lock (_gate) _physicalInstances.TryGetValue(physical, out instance);
        int result = Original<CreateDevice>(instance, "vkCreateDevice")(physical, info, allocator, device);
        if (result == 0 && device != null)
        {
            try
            {
                var queueFlags = new Dictionary<uint, uint>();
                var getProperties = Original<GetQueueProperties>(instance, "vkGetPhysicalDeviceQueueFamilyProperties");
                uint count = 0;
                getProperties(physical, &count, null);
                if (count <= 1024)
                {
                    var properties = new QueueProperties[count];
                    fixed (QueueProperties* pointer = properties)
                    {
                        getProperties(physical, &count, pointer);
                        for (uint i = 0; i < count; i++) queueFlags[i] = properties[i].Flags;
                    }
                }
                bool deviceGroup = false;
                var header = (StructureHeader*)info;
                nint next = header == null ? 0 : header->Next;
                for (int depth = 0; next != 0 && depth < 128; depth++)
                {
                    header = (StructureHeader*)next;
                    if (header->Type == 1000070001) { deviceGroup = true; break; } // VkDeviceGroupDeviceCreateInfo
                    next = header->Next;
                }
                lock (_gate) _devices[*device] = new DeviceState(physical, instance, queueFlags, deviceGroup);
            }
            catch (Exception error) { Report(error); }
        }
        return result;
    }

    private void OnGetDeviceQueue(nint device, uint family, uint index, nint* queue)
    {
        Original<GetQueue>(device, "vkGetDeviceQueue")(device, family, index, queue);
        if (queue != null) CaptureQueue(device, *queue, family, index);
    }

    private void OnGetDeviceQueue2(nint device, QueueInfo2* info, nint* queue)
    {
        Original<GetQueue2>(device, "vkGetDeviceQueue2")(device, info, queue);
        if (queue != null && info != null && info->Flags == 0) CaptureQueue(device, *queue, info->Family, info->Index);
    }

    private void CaptureQueue(nint device, nint queue, uint family, uint index)
    {
        try
        {
            lock (_gate)
            {
                uint flags = 0;
                if (_devices.TryGetValue(device, out var state)) state.QueueFlags.TryGetValue(family, out flags);
                _queues[queue] = new VulkanQueueInfo(device, queue, family, index, flags);
            }
        }
        catch (Exception error) { Report(error); }
    }

    private int OnCreateSwapchain(nint device, SwapchainCreateInfo* info, nint allocator, ulong* swapchain)
    {
        int result = Original<CreateSwapchain>(device, "vkCreateSwapchainKHR")(device, info, allocator, swapchain);
        if (result == 0 && info != null && swapchain != null)
        {
            try
            {
                lock (_gate)
                {
                    _devices.TryGetValue(device, out var state);
                    // Unknown extension chains/layered/protected swapchains are observed, never rendered.
                    var families = info->QueueFamilyCount <= 1024 && info->QueueFamilies != null
                        ? new ReadOnlySpan<uint>(info->QueueFamilies, (int)info->QueueFamilyCount).ToArray() : [];
                    var metadata = new VulkanSwapchainInfo(state?.Instance ?? 0, state?.PhysicalDevice ?? 0,
                        device, *swapchain, info->Surface, info->Format, info->Width, info->Height,
                        info->MinImageCount, Array.Empty<ulong>(), info->SharingMode, Array.AsReadOnly(families), ++_generation,
                        info->Usage, info->Layers, info->Flags,
                        Array.AsReadOnly(state?.QueueFlags.Where(p => (p.Value & 1) != 0).Select(p => p.Key).ToArray() ?? []));
                    _swapchains[(device, *swapchain)] = metadata;
                    if (info->Next == 0 && info->Flags == 0 && info->Layers == 1 && state?.DeviceGroup != true)
                        RefreshImages(device, *swapchain);
                }
            }
            catch (Exception error) { Report(error); }
        }
        return result;
    }

    private void RefreshImages(nint device, ulong swapchain)
    {
        var get = Original<GetSwapchainImages>(device, "vkGetSwapchainImagesKHR");
        uint count = 0;
        if (get(device, swapchain, &count, null) != 0 || count == 0 || count > 4096) return;
        var images = new ulong[count];
        fixed (ulong* pointer = images)
            if (get(device, swapchain, &count, pointer) != 0) return;
        if (_swapchains.TryGetValue((device, swapchain), out var state))
            _swapchains[(device, swapchain)] = state with { Images = Array.AsReadOnly(images.Take((int)count).ToArray()) };
    }

    private int OnGetSwapchainImages(nint device, ulong swapchain, uint* count, ulong* images) =>
        Original<GetSwapchainImages>(device, "vkGetSwapchainImagesKHR")(device, swapchain, count, images);

    private int OnQueuePresent(nint queue, PresentInfo* info)
    {
        VulkanQueueInfo queueInfo;
        lock (_gate) _queues.TryGetValue(queue, out queueInfo);
        var original = Original<QueuePresent>(queueInfo.Device, "vkQueuePresentKHR");
        if (_presenting || _disposed || _suspended || _renderer is null || info == null || info->Next != 0 ||
            info->SwapchainCount == 0 || info->SwapchainCount > 64 || info->WaitCount > 4096 ||
            info->Swapchains == null || info->ImageIndices == null ||
            (info->WaitCount != 0 && info->Waits == null) || (queueInfo.Flags & 1) == 0)
            return original(queue, info);

        _presenting = true;
        ulong[] waits = [];
        bool submitted = false;
        try
        {
            waits = new ReadOnlySpan<ulong>(info->Waits, (int)info->WaitCount).ToArray();
            lock (_gate)
            {
                if (_disposed || _suspended || _renderer is null) return original(queue, info);
                for (uint i = 0; i < info->SwapchainCount; i++)
                {
                    if (!_swapchains.TryGetValue((queueInfo.Device, info->Swapchains[i]), out var swapchain) ||
                        swapchain.Device != queueInfo.Device || swapchain.Images.Count == 0 ||
                        info->ImageIndices[i] >= swapchain.Images.Count || swapchain.Width == 0 || swapchain.Height == 0)
                        continue;
                    var frame = new VulkanPresentFrame(swapchain, queueInfo, info->ImageIndices[i], Array.AsReadOnly(waits));
                    if (_renderer.TryRender(frame, out ulong complete))
                    {
                        if (complete == 0)
                        {
                            Report(new InvalidOperationException("Vulkan renderer submitted without a completion semaphore; refusing an unsafe present."));
                            return -4;
                        }
                        waits = [complete];
                        submitted = true;
                    }
                }
            }
        }
        catch (Exception error) { Report(error); }
        finally { _presenting = false; }
        // A later renderer may fail after an earlier swapchain successfully submitted work.
        // Never then wait again on application semaphores already consumed by that submission.
        if (submitted)
        {
            var patched = *info;
            fixed (ulong* pointer = waits)
            {
                patched.WaitCount = (uint)waits.Length;
                patched.Waits = pointer;
                return original(queue, &patched);
            }
        }
        return original(queue, info);
    }

    private void OnDestroySwapchain(nint device, ulong swapchain, nint allocator)
    {
        var original = Original<DestroySwapchain>(device, "vkDestroySwapchainKHR");
        lock (_gate)
        {
            try { ReleaseSwapchain(device, swapchain); }
            catch (Exception error)
            {
                _suspended = true;
                _nativeDestroyFailure = new InvalidOperationException("Overlay resources failed to release before native swapchain destruction. Rendering is disabled; retain the renderer until process exit.", error);
                Report(_nativeDestroyFailure);
            }
        }
        original(device, swapchain, allocator);
    }

    private void ReleaseSwapchain(nint device, ulong handle)
    {
        if (!_swapchains.TryGetValue((device, handle), out var metadata)) return;
        if (_renderer is not null)
        {
            int result = Original<DeviceWaitIdle>(device, "vkDeviceWaitIdle")(device);
            if (result is 0 or -4) _renderer.Release(metadata); // Device-lost also permits teardown.
            else throw new InvalidOperationException($"vkDeviceWaitIdle returned {result}; renderer release skipped.");
        }
        _swapchains.Remove((device, handle));
    }

    private void OnDestroyDevice(nint device, nint allocator)
    {
        var original = Original<DestroyDevice>(device, "vkDestroyDevice");
        lock (_gate)
        {
            foreach (var pair in _swapchains.Where(p => p.Value.Device == device).ToArray())
            {
                try { ReleaseSwapchain(device, pair.Key.Handle); }
                catch (Exception error)
                {
                    _suspended = true;
                    _nativeDestroyFailure = new InvalidOperationException("Overlay resources failed to release before native device destruction. Retain the renderer until process exit.", error);
                    Report(_nativeDestroyFailure);
                }
            }
            foreach (nint queue in _queues.Where(p => p.Value.Device == device).Select(p => p.Key).ToArray()) _queues.Remove(queue);
            _devices.Remove(device);
            RemoveDispatch(device);
        }
        original(device, allocator);
    }

    private void RemoveDispatch(nint dispatch)
    {
        foreach (var key in _resolved.Keys.Where(p => p.Dispatch == dispatch).ToArray()) _resolved.Remove(key);
    }

    private void Report(Exception error)
    { try { _diagnostic?.Invoke(error); } catch { } }

    public void Dispose()
    {
        Quiesce();
        lock (_gate)
        {
            if (_disposed) return;
            if (_nativeDestroyFailure is not null) throw _nativeDestroyFailure;
            foreach (var pair in _swapchains.ToArray()) ReleaseSwapchain(pair.Value.Device, pair.Key.Handle);
            // An application may retain the proc-address delegates returned by Redirect. Those
            // delegates still need the original trampolines, even with a factory whose Dispose
            // would free them. Disable and retain the handles instead of disposing them.
            for (int i = _disableHooks.Count - 1; i >= 0; i--) _disableHooks[i]();
            _renderer = null;
            _diagnostic = null;
            _disposed = true;
            _enabled = false;
            // Proc-address callbacks may be cached by the application. Keep their delegates and
            // loader alive; they become transparent dispatchers after disposal.
            RetainedDispatchers.Add(this);
        }
    }

    public void Quiesce()
    {
        if (_presenting) throw new InvalidOperationException("Cannot drain Vulkan presentation inside its own callback.");
        IQuiescentResource[] resources;
        lock (_gate)
        {
            _suspended = true;
            foreach (var disable in _disableHooks) disable();
            resources = _installed.OfType<IQuiescentResource>().ToArray();
        }
        foreach (var resource in resources) resource.Quiesce();
    }

    private static readonly System.Collections.Concurrent.ConcurrentBag<VulkanGraphicsHook> RetainedDispatchers = new();
}
