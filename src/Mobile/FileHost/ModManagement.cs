using System.Text.Json;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;

namespace StArray.ModManager.Mobile;

internal sealed partial class ModManagement(string root, string stateDirectory, IServiceProvider? services)
{
    private readonly DirectoryModSource _source = new(Path.Combine(root, "mods"));
    private readonly string _settings = Path.Combine(stateDirectory, "interface.json");
    private record Settings(float UiScale, float ScrollbarWidth, float GrabSize, float FontScale = 1);
    public bool PickRequested { get; set; }

    public void Initialize() => Run(async () =>
    {
        Directory.CreateDirectory(stateDirectory);
        Directory.CreateDirectory(DirectoryPath);
        _disabled = SelectionFile.Load(stateDirectory, _disabled);
        if (File.Exists(_settings) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(_settings)) is {} s)
        {
            UiScale = Math.Clamp(s.UiScale, .85f, 1.5f);
            FontScale = Math.Clamp(s.FontScale, .75f, 1.5f);
            ScrollbarWidth = Math.Clamp(s.ScrollbarWidth, 12, 28);
            GrabSize = Math.Clamp(s.GrabSize, 16, 36);
        }
        await StartHost();
    });

    public void Import() => PickRequested = true;

    public void Install(string path) => Run(async () =>
    {
        string name = Path.GetFileName(path);
        if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a Mod DLL. For packages, copy the folder to mods using Files.");
        await Task.Run(async () =>
        {
            // Validate the copy outside the discovery tree before publishing it.
            string staging = Path.Combine(root, $".import-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            try
            {
                string staged = Path.Combine(staging, Path.ChangeExtension(name, ".dll"));
                File.Copy(path, staged);
                var source = new DirectoryModSource(staging, maxDepth: 0);
                if (!await source.DiscoverAsync().AnyAsync())
                    throw new InvalidDataException("A standalone Mod DLL must declare ModEntryPoint.");
                File.Move(staged, Path.Combine(DirectoryPath, Path.GetFileName(staged)), overwrite: false);
            }
            finally { Directory.Delete(staging, recursive: true); }
        });
        AddLog($"Installed {name}");
        await Scan();
        await ReloadIfActive();
    });

    private static async Task Store<T>(string path, T value)
    {
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, true);
    }

    private Task StoreSelection(HashSet<string> disabled) => SelectionFile.Save(stateDirectory, disabled);

    public void SaveSettings() => Run(async () =>
    {
        await Store(_settings, new Settings(UiScale, ScrollbarWidth, GrabSize, FontScale));
        Status = "Settings saved";
        AddLog(Status);
    });

    private ModManagerHostBuilder CreateBuilder(IModSource selection)
    {
        var builder = ModManagerHost.CreateBuilder(root).AddModSource(selection)
            .UseModInstallDirectory("mods").UseModDataDirectory("mod-data");
        return services is null ? builder : builder.UseServices(services);
    }

    private static void WriteLog(string message, Exception? error) =>
        System.Diagnostics.Debug.WriteLine($"{message} {error}");
}
