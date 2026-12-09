using System.IO.Compression;
using Android.Content;
using Android.Provider;
using Android.Util;
using StArray.ModManager.Mods;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Android.Manager;

internal static class ModPackageImport
{
    private const long MaxBytes = 128 * 1024 * 1024;
    private const int MaxEntries = 4096;

    public static async Task<string> Install(ContentResolver resolver, Uri uri, string modsDirectory)
    {
        using var cursor = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        string? name = cursor?.MoveToFirst() == true ? cursor.GetString(0) : null;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', '\0']) >= 0)
            throw new InvalidDataException("The selected file has no usable name.");
        var extension = Path.GetExtension(name).ToLowerInvariant();
        var packageName = Path.GetFileNameWithoutExtension(name);
        if (extension is not (".dll" or ".zip") || string.IsNullOrWhiteSpace(packageName) || packageName is "." or "..")
            throw new InvalidDataException("Select a Mod DLL or ZIP package.");

        Directory.CreateDirectory(modsDirectory);
        var destination = Path.Combine(modsDirectory, packageName);
        if (Path.Exists(destination))
            throw new IOException($"A package named {packageName} already exists.");
        // Stage alongside the Mod directory so discovery never sees an incomplete install.
        var staging = Path.Combine(Path.GetDirectoryName(modsDirectory)!, $".mod-import-{Guid.NewGuid():N}");
        var content = Path.Combine(staging, "package");
        Directory.CreateDirectory(content);
        try
        {
            var inputPath = extension == ".zip" ? Path.Combine(staging, "input.zip")
                : Path.Combine(content, packageName + ".dll");
            using (var input = resolver.OpenInputStream(uri) ?? throw new IOException("Could not open the selected file."))
            await using (var output = File.Create(inputPath))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) != 0)
                {
                    if (output.Length + read > MaxBytes)
                        throw new InvalidDataException("The selected package exceeds 128 MB.");
                    await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                }
            }

            if (extension == ".zip")
            {
                using var archive = ZipFile.OpenRead(inputPath);
                if (archive.Entries.Count > MaxEntries || archive.Entries.Sum(entry => entry.Length) > MaxBytes)
                    throw new InvalidDataException("The ZIP exceeds 128 MB unpacked or contains more than 4096 entries.");
                archive.ExtractToDirectory(content);
            }

            var root = await FindPackageRoot(content).ConfigureAwait(false);
            Directory.Move(root, destination);
            return packageName;
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Warn(ManagerFactory.LogTag, $"Could not remove import staging: {error.Message}");
            }
        }
    }

    private static async Task<string> FindPackageRoot(string root)
    {
        while (true)
        {
            await foreach (var candidate in new DirectoryModSource(root, maxDepth: 0).DiscoverAsync().ConfigureAwait(false))
            {
                if (!File.Exists(candidate.AssemblyPath))
                    throw new InvalidDataException("The Mod manifest references a missing entry DLL.");
                return root;
            }

            var children = Directory.EnumerateDirectories(root)
                .Where(path => Path.GetFileName(path) != "__MACOSX").Take(2).ToArray();
            if (children.Length != 1)
                throw new InvalidDataException("The package needs a mod.json or DLL with a ModEntryPoint.");
            root = children[0];
        }
    }
}
