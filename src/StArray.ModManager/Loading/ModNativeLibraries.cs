using System.Security.Cryptography;
using System.Text;
using StArray.ModManager.Backend.Common.Native;

namespace StArray.ModManager.Loading;

internal interface IModNativeLibraryContext
{
    string? NativeLibraryCacheDirectory { get; }
}

internal static class ModNativeLibraries
{
    internal static bool TryAcquireMapped(string libraryName, out nint handle)
    {
        handle = 0;
        if (!(OperatingSystem.IsAndroid() || OperatingSystem.IsLinux()) ||
            string.IsNullOrWhiteSpace(libraryName)) return false;
        try
        {
            if (Path.IsPathFullyQualified(libraryName))
                return LoadedNativeLibrary.TryAcquire(libraryName, out handle);
            if (!IsBareName(libraryName)) return false;

            var names = RuntimeNativeLibraries.CandidateFileNames(libraryName).ToArray();
            foreach (var name in names)
                if (LoadedNativeLibrary.TryAcquire(name, out handle)) return true;

            // A module opened by path may have no matching SONAME. Ask the linker
            // about the mapped path to obtain a handle and confirm that it owns it.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines("/proc/self/maps"))
            {
                var fields = line.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != 6 || !fields[5].StartsWith('/')) continue;
                var path = fields[5];
                if (names.Contains(Path.GetFileName(path), StringComparer.Ordinal) &&
                    seen.Add(path) && LoadedNativeLibrary.TryAcquire(path, out handle)) return true;
            }
        }
        catch (IOException) { /* Continue with package probing if procfs is unavailable. */ }
        catch (UnauthorizedAccessException) { }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return false;
    }

    internal static string? Find(string libraryName, string modDirectory)
    {
        if (!IsBareName(libraryName)) return null;

        var fileNames = RuntimeNativeLibraries.CandidateFileNames(libraryName).ToArray();
        foreach (var directory in RuntimeNativeLibraries.EnumerateDirectories(modDirectory).Prepend(modDirectory))
        foreach (var fileName in fileNames)
        {
            var path = Path.Combine(directory, fileName);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    internal static bool IsBareName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !Path.IsPathRooted(name) &&
        !name.Contains('/') && !name.Contains('\\');

    internal static string Prepare(string path, string? cacheDirectory)
    {
        if (!OperatingSystem.IsAndroid()) return path;

        if (cacheDirectory is null)
            throw new InvalidOperationException("Set the app-private Mod native library cache directory on the Android host builder.");

        return StageAndroidLibraries(path, cacheDirectory);
    }

    internal static string StageAndroidLibraries(string path, string cacheDirectory)
    {
        string source = Path.GetDirectoryName(path)!;
        // Keep sibling ELF libraries together so dependencies using $ORIGIN still resolve.
        var libraries = Directory.EnumerateFiles(source)
            .Where(file => Path.GetFileName(file).EndsWith(".so", StringComparison.Ordinal) ||
                Path.GetFileName(file).Contains(".so.", StringComparison.Ordinal))
            .Append(path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(file => (Path: file, Name: Path.GetFileName(file), Hash: HashFile(file))).ToArray();

        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        fingerprint.AppendData(Encoding.UTF8.GetBytes(source + "\0"));
        foreach (var library in libraries)
        {
            fingerprint.AppendData(Encoding.UTF8.GetBytes(library.Name + "\0"));
            fingerprint.AppendData(library.Hash);
        }

        string destination = Path.Combine(cacheDirectory, Convert.ToHexString(fingerprint.GetHashAndReset()));
        string cachedLibrary = Path.Combine(destination, Path.GetFileName(path));
        if (File.Exists(cachedLibrary)) return cachedLibrary;

        Directory.CreateDirectory(cacheDirectory);
        string staging = Path.Combine(cacheDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var library in libraries)
            {
                string stagedLibrary = Path.Combine(staging, library.Name);
                File.Copy(library.Path, stagedLibrary);
                if (!HashFile(stagedLibrary).AsSpan().SequenceEqual(library.Hash))
                    throw new IOException($"Native library changed during staging: {library.Path}");
            }

            try { Directory.Move(staging, destination); }
            catch (IOException) when (File.Exists(cachedLibrary)) { /* Another load published the same files. */ }
            return cachedLibrary;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static byte[] HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }
}
