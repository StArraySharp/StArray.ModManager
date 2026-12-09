using System.Reflection;
using System.Runtime.InteropServices;
using ImGui4NET.Backend.DirectX11;
using ImGui4NET.Backend.DirectX12;
using ImGui4NET.Backend.OpenGL3;
using ImGui4NET.Backend.Win32;
using StArray.ModManager.Backend.Common.Native;
using StArray.ModManager.ImGui;

namespace StArray.ModManager.Windows.Bootstrap;

/// <summary>
/// Resolves only the explicitly selected ImGui4NET native dependencies from the manager's trusted
/// deployment. It never modifies process-wide DLL search directories or searches Mod roots.
/// </summary>
internal sealed class CoreholdNativeLibraries : IDisposable
{
    // The CLR and native backends can cache imports, function pointers and module return addresses.
    // Removing resolver subscriptions does not make unloading the corresponding DLL safe.
    private static readonly object LibraryGate = new();
    private static readonly Dictionary<string, nint> LoadedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IDisposable> _registrations = [];
    private readonly Dictionary<string, nint> _selected = new(StringComparer.OrdinalIgnoreCase);

    internal CoreholdNativeLibraries(CoreholdOptions options, Action<string, Exception?> diagnostic)
    {
        if (options.Graphics == CoreholdGraphicsApi.None) return;
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("The pinned ImGui4NET Windows native deployment supports x64.");
        try
        {
            // Load core ImGui before its native backends, which depend on that same native module.
            Select("imgui", options.BaseDirectory);
            var assemblies = new HashSet<Assembly> { typeof(ImGui4NET.ImGui).Assembly, typeof(ImGuiFrameSink).Assembly };
            if ((options.Graphics & CoreholdGraphicsApi.OpenGL) != 0)
            {
                Select("imgui_backend_opengl3", options.BaseDirectory);
                assemblies.Add(typeof(ImGui_ImplOpenGL3).Assembly);
            }
            if ((options.Graphics & CoreholdGraphicsApi.Direct3D11) != 0)
            {
                Select("imgui_backend_directx11", options.BaseDirectory);
                assemblies.Add(typeof(ImGui_ImplDirectX11).Assembly);
            }
            if ((options.Graphics & CoreholdGraphicsApi.Direct3D12) != 0)
            {
                Select("imgui_backend_directx12", options.BaseDirectory);
                assemblies.Add(typeof(ImGui_ImplDirectX12).Assembly);
            }
            Select("imgui_backend_win32", options.BaseDirectory);
            assemblies.Add(typeof(ImGui_ImplWin32).Assembly);
            foreach (var assembly in assemblies)
                _registrations.Add(NativeLibraryResolver.Register(assembly, Resolve, priority: 100,
                    onError: error => diagnostic("Corehold native-library resolver failed.", error)));
        }
        catch { Dispose(); throw; }
    }

    private void Select(string name, string directory)
    {
        var baseDirectory = Path.GetFullPath(directory);
        var file = name + ".dll";
        var candidates = new[]
        {
            Path.Combine(baseDirectory, file),
            Path.Combine(baseDirectory, "runtimes", "win-x64", "native", file)
        };
        string path = candidates.FirstOrDefault(File.Exists)
            ?? throw new DllNotFoundException($"Corehold cannot find {file}. Deploy the pinned Windows x64 native dependencies beside the manager assembly or in runtimes/win-x64/native.");
        lock (LibraryGate)
        {
            if (!LoadedPaths.TryGetValue(path, out nint handle))
            {
                handle = NativeLibrary.Load(path);
                LoadedPaths.Add(path, handle);
            }
            _selected.Add(name, handle);
        }
    }

    private nint Resolve(in NativeLibraryRequest request)
    {
        string name = request.LibraryName;
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return _selected.GetValueOrDefault(name);
    }

    public void Dispose()
    {
        // Call only after all owned graphics sessions retire. Native handles remain resident.
        for (int i = _registrations.Count - 1; i >= 0; i--) _registrations[i].Dispose();
        _registrations.Clear();
    }
}
