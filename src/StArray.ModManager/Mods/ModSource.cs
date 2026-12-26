using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace StArray.ModManager.Mods;

public sealed record ModCandidate(string AssemblyPath, string? EntryType = null, string? ExpectedId = null);

public interface IModSource
{
    IAsyncEnumerable<ModCandidate> DiscoverAsync(CancellationToken cancellationToken = default);
}

/// <summary>Bounded discovery without loading or executing candidate assemblies.</summary>
public sealed class DirectoryModSource : IModSource
{
    public string DirectoryPath { get; }
    public int MaxDepth { get; }

    public DirectoryModSource(string directoryPath, int maxDepth = 1)
    {
        DirectoryPath = Path.GetFullPath(directoryPath);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);
        MaxDepth = maxDepth;
    }

    public async IAsyncEnumerable<ModCandidate> DiscoverAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(DirectoryPath)) yield break;
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((DirectoryPath, 0));
        while (pending.TryDequeue(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var manifestPath = Path.Combine(directory.Path, "mod.json");
            if (File.Exists(manifestPath))
            {
                await using var stream = File.OpenRead(manifestPath);
                var manifest = await JsonSerializer.DeserializeAsync<Manifest>(stream,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, cancellationToken)
                    ?? throw new InvalidDataException($"Empty Mod manifest: {manifestPath}");
                if (string.IsNullOrWhiteSpace(manifest.Assembly))
                    throw new InvalidDataException($"Missing assembly in {manifestPath}");
                var assemblyPath = Path.GetFullPath(manifest.Assembly, directory.Path);
                var relative = Path.GetRelativePath(directory.Path, assemblyPath);
                if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../") || relative.StartsWith("..\\"))
                    throw new InvalidDataException($"Mod entry must be inside its package: {manifestPath}");
                yield return new(assemblyPath, manifest.EntryType, manifest.Id);
            }
            else
            {
                foreach (var dll in Directory.EnumerateFiles(directory.Path, "*.dll").Order(StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = ReadLegacyEntryPoint(dll);
                    if (entry is not null) yield return new(dll, entry);
                }
            }
            if (directory.Depth >= MaxDepth) continue;
            foreach (var child in Directory.EnumerateDirectories(directory.Path).Order(StringComparer.Ordinal))
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    pending.Enqueue((child, directory.Depth + 1));
        }
    }

    private static string? ReadLegacyEntryPoint(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return null;
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) return null;
            // Platform metadata can follow the entry point in the attribute table.
            string? entry = null;
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(handle);
                EntityHandle type;
                if (attribute.Constructor.Kind == HandleKind.MemberReference)
                    type = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                else if (attribute.Constructor.Kind == HandleKind.MethodDefinition)
                    type = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
                else continue;
                string name, ns;
                if (type.Kind == HandleKind.TypeReference)
                {
                    var reference = reader.GetTypeReference((TypeReferenceHandle)type);
                    name = reader.GetString(reference.Name); ns = reader.GetString(reference.Namespace);
                }
                else if (type.Kind == HandleKind.TypeDefinition)
                {
                    var definition = reader.GetTypeDefinition((TypeDefinitionHandle)type);
                    name = reader.GetString(definition.Name); ns = reader.GetString(definition.Namespace);
                }
                else continue;
                if (name == "AssemblyMetadataAttribute" && ns == "System.Reflection")
                {
                    var metadata = reader.GetBlobReader(attribute.Value);
                    if (metadata.ReadUInt16() == 1 && metadata.ReadSerializedString() == "StArray.ModManager.Platform" &&
                        metadata.ReadSerializedString() == "android" && !OperatingSystem.IsAndroid())
                        return null;
                    continue;
                }
                if (name != "ModEntryPointAttribute" || ns != "StArray.ModManager.Runtime") continue;
                var blob = reader.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) return null;
                // A serialized System.Type is assembly-qualified; entry types are not generic.
                entry = blob.ReadSerializedString()?.Split(',')[0].Trim();
            }
            return entry;
        }
        catch (BadImageFormatException) { /* Native DLLs are not Mod entries. */ }
        return null;
    }

    private sealed record Manifest(string Assembly, string? EntryType, string? Id);
}
