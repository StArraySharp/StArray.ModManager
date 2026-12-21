using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGui4NET;
using StArray.ModManager.ImGui;
using StArray.ModManager.Mobile;

namespace StArray.ModManager.iOS;

public static class IosEntry
{
    // Resume asynchronous host operations on the render thread between frames.
    private sealed class FrameContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<Action> _pending = new();
        public override void Post(SendOrPostCallback d, object? state) => _pending.Enqueue(() => d(state));
        public void Drain()
        {
            while (_pending.TryDequeue(out var action)) action();
        }
    }

    private static readonly FrameContext Frames = new();
    private static int _drawing;
    private static Thread? _renderThread;
    private static ModManagement? _manager;
    private static ModManagerPanel? _panel;

    // The first call prepares fonts before NewFrame. Subsequent calls draw inside the Metal frame.
    public static nint Draw(nint rootPointer, nint importPointer)
    {
        if (Interlocked.CompareExchange(ref _drawing, 1, 0) != 0)
            return Marshal.StringToCoTaskMemUTF8("Concurrent or recursive ImGui frame.");
        var previous = SynchronizationContext.Current;
        try
        {
            if (_renderThread is not null && Thread.CurrentThread != _renderThread)
                throw new InvalidOperationException("ImGui frames must stay on the original render thread.");
            SynchronizationContext.SetSynchronizationContext(Frames);
            if (_manager is null)
            {
                if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
                    throw new PlatformNotSupportedException("The iOS CoreCLR build must support JIT compilation.");

                var probe = new System.Reflection.Emit.DynamicMethod("SmmJitProbe", typeof(int), Type.EmptyTypes);
                var il = probe.GetILGenerator();
                il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4, 42);
                il.Emit(System.Reflection.Emit.OpCodes.Ret);
                if (probe.CreateDelegate<Func<int>>()() != 42)
                    throw new InvalidOperationException("The JIT probe returned an unexpected result.");

                var root = Marshal.PtrToStringUTF8(rootPointer) ?? throw new ArgumentNullException(nameof(rootPointer));
                SeedExample(root, AppContext.BaseDirectory);
                var manager = new ModManagement(root, root, IosHookServices.Instance);
                var panel = new ModManagerPanel(manager, 1, (int)(ImGuiWindowFlags.ImGuiWindowFlags_NoMove |
                    ImGuiWindowFlags.ImGuiWindowFlags_NoResize | ImGuiWindowFlags.ImGuiWindowFlags_NoCollapse));
                panel.InitializeStyle();
                manager.Initialize();
                _renderThread = Thread.CurrentThread;
                _panel = panel;
                _manager = manager;
                return 0;
            }
            Frames.Drain();
            if (Marshal.PtrToStringUTF8(importPointer) is {} path) _manager.Install(path);
            _panel!.Draw();
            if (!_manager.PickRequested) return 0;
            _manager.PickRequested = false;
            return 1;
        }
        catch (Exception error)
        {
            return Marshal.StringToCoTaskMemUTF8(error.ToString());
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Volatile.Write(ref _drawing, 0);
        }
    }

    internal static void SeedExample(string root, string managedDirectory)
    {
        string mods = Path.Combine(root, "mods");
        if (Directory.Exists(mods)) return;
        string example = Path.GetFullPath("../sample-mods/HelloMod.dll", managedDirectory);
        if (!File.Exists(example))
            throw new FileNotFoundException("Missing bundled Hello Mod. Check the app bundle layout.", example);

        // Publish the directory only after a complete copy. Existing installations are user-owned.
        string staging = Path.Combine(root, $".seed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            File.Copy(example, Path.Combine(staging, "HelloMod.dll"));
            Directory.Move(staging, mods);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    public static void Free(nint result) => Marshal.FreeCoTaskMem(result);
}
