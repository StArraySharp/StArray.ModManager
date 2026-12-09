using StArray.ModManager.Il2Cpp;

namespace StArray.ModManager.Windows.Bootstrap;

[Flags]
public enum CoreholdGraphicsApi { None = 0, OpenGL = 1, Direct3D11 = 2, Direct3D12 = 4 }

/// <summary>Paths are resolved once against the entry assembly directory, never the runtime directory.</summary>
public sealed record CoreholdOptions
{
    public required string BaseDirectory { get; init; }
    public required string[] ModDirectories { get; init; }
    public required string DataDirectory { get; init; }
    public string? InstallDirectory { get; init; }
    public string? LogPath { get; init; }
    public CoreholdGraphicsApi Graphics { get; init; }
    public bool PanelVisible { get; init; } = true;
    public bool UseUnity { get; init; }
    public Il2CppGcHandleAbi? UnityGcHandleAbi { get; init; }

    public static CoreholdOptions Parse(IReadOnlyList<string> arguments, string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        var root = Path.GetFullPath(baseDirectory);
        var mods = new List<string>();
        string data = "../data", install = "../mods";
        string? log = "../logs/modmanager.log";
        var graphics = CoreholdGraphicsApi.None;
        Il2CppGcHandleAbi? gcHandleAbi = null;
        bool visible = true, positional = false, unity = false;
        var flags = new HashSet<string>(StringComparer.Ordinal);
        string Absolute(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return Path.GetFullPath(path, root);
        }
        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i] ?? throw new ArgumentException("Corehold arguments cannot be null.");
            string Value()
            {
                if (++i >= arguments.Count || string.IsNullOrWhiteSpace(arguments[i]) ||
                    arguments[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"{argument} requires a value.");
                return arguments[i];
            }
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                if (positional || i != 0) throw new ArgumentException("Only the first argument may be a positional Mods directory.");
                positional = true;
                mods.Add(Absolute(argument));
                continue;
            }
            // Multiple roots are useful; other duplicate flags are likely a deployment mistake.
            if (argument != "--mods" && !flags.Add(argument)) throw new ArgumentException($"Duplicate option: {argument}");
            switch (argument)
            {
                case "--mods": mods.Add(Absolute(Value())); break;
                case "--data": data = Value(); break;
                case "--install": install = Value(); break;
                case "--log": log = Value(); break;
                case "--no-log": log = null; break;
                case "--hidden": visible = false; break;
                case "--unity": unity = true; break;
                case "--unity-gchandles":
                    gcHandleAbi = Value() switch
                    {
                        "legacy" => Il2CppGcHandleAbi.LegacyUInt32,
                        "pointer" => Il2CppGcHandleAbi.PointerSized,
                        _ => throw new ArgumentException("Choose --unity-gchandles legacy or pointer.")
                    };
                    break;
                case "--graphics":
                    graphics = Value().ToLowerInvariant() switch
                    {
                        "none" => CoreholdGraphicsApi.None,
                        "gl" => CoreholdGraphicsApi.OpenGL,
                        "dx11" => CoreholdGraphicsApi.Direct3D11,
                        "dx12" => CoreholdGraphicsApi.Direct3D12,
                        "directx" => CoreholdGraphicsApi.Direct3D11 | CoreholdGraphicsApi.Direct3D12,
                        "all" => CoreholdGraphicsApi.OpenGL | CoreholdGraphicsApi.Direct3D11 | CoreholdGraphicsApi.Direct3D12,
                        var value => throw new ArgumentException($"Unknown graphics API: {value}")
                    };
                    break;
                default: throw new ArgumentException($"Unknown Corehold option: {argument}");
            }
        }
        if (flags.Contains("--log") && flags.Contains("--no-log"))
            throw new ArgumentException("Choose either --log or --no-log.");
        if (gcHandleAbi is not null && !unity) throw new ArgumentException("--unity-gchandles requires --unity.");
        if (mods.Count == 0) mods.Add(Absolute("../mods"));
        return new CoreholdOptions
        {
            BaseDirectory = root,
            ModDirectories = mods.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray(),
            DataDirectory = Absolute(data), InstallDirectory = Absolute(install),
            LogPath = log is null ? null : Absolute(log),
            Graphics = graphics, PanelVisible = visible, UseUnity = unity, UnityGcHandleAbi = gcHandleAbi
        };
    }
}
