namespace StArray.ModManager.Backend.Common.Graphics.Vulkan;

/// <summary>Immutable metadata captured from successful Vulkan creation calls.</summary>
public sealed record VulkanSwapchainInfo(
    nint Instance, nint PhysicalDevice, nint Device, ulong Handle, ulong Surface,
    uint Format, uint Width, uint Height, uint MinImageCount,
    IReadOnlyList<ulong> Images, uint SharingMode, IReadOnlyList<uint> QueueFamilyIndices,
    long Generation, uint ImageUsage, uint ImageArrayLayers, uint Flags,
    IReadOnlyList<uint> GraphicsQueueFamilies);

public readonly record struct VulkanQueueInfo(nint Device, nint Handle, uint FamilyIndex, uint Index, uint Flags);

public readonly record struct VulkanPresentFrame(
    VulkanSwapchainInfo Swapchain, VulkanQueueInfo Queue, uint ImageIndex,
    IReadOnlyList<ulong> WaitSemaphores);

/// <summary>
/// Optional Vulkan overlay submission. All handles are borrowed. The implementation owns its
/// command pools, buffers, image views, render passes, fences and synchronization objects.
/// </summary>
public interface IVulkanOverlayRenderer
{
    /// <summary>
    /// Return true only after successfully submitting work that waits on every supplied binary
    /// semaphore, returns the image to PRESENT_SRC_KHR, and signals completionSemaphore.
    /// The returned semaphore replaces the application's present waits. Return false without
    /// submitting or consuming any supplied semaphore. Never throw after a successful submission.
    /// A renderer must skip unsupported queue families, layouts, device groups and pNext features.
    /// Semaphore reuse must follow presentation completion, not just the rendering fence.
    /// </summary>
    bool TryRender(in VulkanPresentFrame frame, out ulong completionSemaphore);

    /// <summary>
    /// Called after vkDeviceWaitIdle and before swapchain/device destruction. Release every
    /// reference to swapchain images. Re-creation receives a new metadata object and generation.
    /// </summary>
    void Release(VulkanSwapchainInfo swapchain);
}
