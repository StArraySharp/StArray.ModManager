using System.Text.Json;

namespace StArray.ModManager.Mobile;

internal static class SelectionFile
{
    public static HashSet<string> Load(string directory, HashSet<string> fallback)
    {
        var path = Path.Combine(directory, "disabled.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path)) ?? fallback : fallback;
    }

    public static async Task Save(string directory, HashSet<string> disabled)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "disabled.json");
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(disabled));
        File.Move(path + ".tmp", path, true);
    }
}
