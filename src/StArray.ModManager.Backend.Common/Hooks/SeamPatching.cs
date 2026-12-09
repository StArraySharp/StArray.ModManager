namespace StArray.ModManager.Backend.Common.Hooks;

/// <summary>Process-wide first-entry-patch coordination for platform defaults and Corehold.</summary>
public static class SeamPatching
{
    private static ISeamPatchCoordinator? s_coordinator;
    internal static ISeamPatchCoordinator HostCoordinator { get; } = new HostBridge();

    /// <summary>Register once before installing native hooks. The host owns this process-lifetime service.</summary>
    public static void Configure(ISeamPatchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        var previous = Interlocked.CompareExchange(ref s_coordinator, coordinator, null);
        if (previous is not null && !ReferenceEquals(previous, coordinator))
            throw new InvalidOperationException("The process patch coordinator has already been configured.");
    }

    private sealed class HostBridge : ISeamPatchCoordinator
    {
        public IDisposable EnterPatch(SeamPatchContext context) =>
            (Volatile.Read(ref s_coordinator) ?? throw new InvalidOperationException(
                "Configure SeamPatching with an ISeamPatchCoordinator covering every native caller before first Hook Enable. " +
                "A cooperative coordinator protects only paths registered with EnterExecution; running applications need host-provided coordination."))
            .EnterPatch(context);
    }
}
