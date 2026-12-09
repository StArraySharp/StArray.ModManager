namespace StArray.ModManager.Backend.Common.Lifetimes;

/// <summary>
/// Stops new owner callbacks and waits for those already executing to finish. Does not release
/// backing GPU/native resources. Must be called outside the resource's own callback; failures
/// retain ownership for a later retry. Scope invokes this before the owner's OnUnload method.
/// </summary>
public interface IQuiescentResource
{
    void Quiesce();
}
