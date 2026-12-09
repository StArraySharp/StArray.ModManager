using Android.App;
using Dalvik.SystemInterop;
using Java.Lang;
using Java.Nio;

namespace StArray.ModManager.Android.Interop;

/// <summary>Creates an optional, in-memory Java class loader for a Mod's raw DEX.</summary>
public static class AndroidModDex
{
    /// <summary>
    /// Creates a loader for one raw DEX. By default, the application's class loader is the parent.
    /// Call LoadClass on the returned loader to resolve an entry point.
    /// </summary>
    /// <remarks>
    /// The caller owns the returned Java peer. Releasing it does not unload Java classes that
    /// remain referenced. This API does not register .NET for Android Java callable wrappers.
    /// </remarks>
    public static InMemoryDexClassLoader Load(byte[] dex, ClassLoader? parent = null)
    {
        ArgumentNullException.ThrowIfNull(dex);
        if (dex.Length == 0) throw new ArgumentException("DEX cannot be empty.", nameof(dex));
        parent ??= Application.Context.ClassLoader ??
            throw new InvalidOperationException("The Android application class loader is unavailable.");
        using var buffer = ByteBuffer.Wrap(dex)!;
        return new InMemoryDexClassLoader(buffer, parent);
    }
}
