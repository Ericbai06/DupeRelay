using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ONI_Together.HeadlessTests;

internal sealed record ManagedAssemblyFile(
    string Path,
    string Sha256,
    long Size,
    ManagedAssemblyIdentity AssemblyIdentity,
    string Mvid,
    IReadOnlyList<ManagedAssemblyIdentity> References,
    IReadOnlyList<string> Dependencies);

internal sealed record ReleaseDependencySet(
    string Digest,
    IReadOnlyList<ManagedAssemblyFile> Files);

internal static class ReleaseDependencyClosure
{
    private const int SchemaVersion = 1;

    internal static ReleaseDependencySet Capture(
        string resolverRoot,
        IReadOnlyCollection<string>? requiredPaths = null)
    {
        string root = Path.GetFullPath(resolverRoot);
        if (!Directory.Exists(root))
            throw new InvalidDataException(
                $"resolver root does not exist: {root}");

        Dictionary<string, ManagedAssemblyMetadata> inventory =
            ManagedAssemblyMetadataReader.ReadInventory(root)
            .ToDictionary(
                metadata => metadata.RelativePath,
                StringComparer.Ordinal);
        var resolver = new ManagedReferenceResolver(inventory.Values);

        HashSet<string> selected = requiredPaths is null
            ? inventory.Keys.ToHashSet(StringComparer.Ordinal)
            : ResolveClosure(requiredPaths, inventory, resolver);
        ManagedAssemblyFile[] files = selected
            .Select(path => ToFile(inventory[path], resolver))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray();
        return new ReleaseDependencySet(ComputeDigest(files), files);
    }

    internal static IReadOnlyList<ManagedAssemblyFile> CaptureExternalClosure(
        string assemblyPath,
        string resolverRoot)
    {
        string root = Path.GetFullPath(resolverRoot);
        IReadOnlyList<ManagedAssemblyMetadata> inventory =
            ManagedAssemblyMetadataReader.ReadInventory(root);
        var resolver = new ManagedReferenceResolver(inventory);
        ManagedAssemblyMetadata entry = ManagedAssemblyMetadataReader.Read(
            Path.GetDirectoryName(Path.GetFullPath(assemblyPath))!,
            Path.GetFullPath(assemblyPath));
        var selected = new Dictionary<string, ManagedAssemblyMetadata>(
            StringComparer.Ordinal)
        {
            [entry.Identity.FullName] = entry,
        };
        var pending = new Queue<ManagedAssemblyMetadata>();
        pending.Enqueue(entry);
        while (pending.TryDequeue(out ManagedAssemblyMetadata? current))
        {
            foreach (ManagedAssemblyIdentity reference in current.References)
            {
                ManagedAssemblyMetadata dependency = resolver.Resolve(
                    reference,
                    current.RelativePath);
                if (selected.TryAdd(dependency.Identity.FullName, dependency))
                    pending.Enqueue(dependency);
            }
        }
        return selected.Values
            .Select(metadata => ToFile(metadata, resolver))
            .OrderBy(file => file.AssemblyIdentity.FullName,
                StringComparer.Ordinal)
            .ToArray();
    }

    internal static ManagedAssemblyFile InspectFile(string assemblyPath)
    {
        string path = Path.GetFullPath(assemblyPath);
        ManagedAssemblyMetadata metadata = ManagedAssemblyMetadataReader.Read(
            Path.GetDirectoryName(path)!, path);
        return new ManagedAssemblyFile(
            metadata.RelativePath,
            metadata.Sha256,
            metadata.Size,
            metadata.Identity,
            metadata.Mvid,
            metadata.References,
            []);
    }

    internal static string ComputeIdentityDigest(
        IReadOnlyList<ManagedAssemblyFile> files)
    {
        string payload = string.Join("\n", files
            .Select(file => file.AssemblyIdentity.FullName)
            .Order(StringComparer.Ordinal)) + "\n";
        return Sha256(Encoding.UTF8.GetBytes(payload));
    }

    internal static string ComputeFileSetDigest(
        IReadOnlyList<ManagedAssemblyFile> files)
        => ComputeDigest(files
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray());

    private static HashSet<string> ResolveClosure(
        IReadOnlyCollection<string> requiredPaths,
        IReadOnlyDictionary<string, ManagedAssemblyMetadata> inventory,
        ManagedReferenceResolver resolver)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<ManagedAssemblyMetadata>();
        foreach (string rawPath in requiredPaths)
        {
            string path = NormalizeRelativePath(rawPath);
            if (!inventory.TryGetValue(path, out ManagedAssemblyMetadata? root))
                throw new InvalidDataException(
                    $"required managed assembly is absent: {path}");
            if (selected.Add(path))
                pending.Enqueue(root);
        }
        while (pending.TryDequeue(out ManagedAssemblyMetadata? current))
        {
            foreach (ManagedAssemblyIdentity reference in current.References)
            {
                ManagedAssemblyMetadata dependency = resolver.Resolve(
                    reference,
                    current.RelativePath);
                if (selected.Add(dependency.RelativePath))
                    pending.Enqueue(dependency);
            }
        }
        return selected;
    }

    private static ManagedAssemblyFile ToFile(
        ManagedAssemblyMetadata metadata,
        ManagedReferenceResolver resolver)
    {
        string[] dependencies = metadata.References
            .Select(reference => resolver.Resolve(
                reference,
                metadata.RelativePath).RelativePath)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return new ManagedAssemblyFile(
            metadata.RelativePath,
            metadata.Sha256,
            metadata.Size,
            metadata.Identity,
            metadata.Mvid,
            metadata.References,
            dependencies);
    }

    private static string ComputeDigest(IReadOnlyList<ManagedAssemblyFile> files)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteStartArray("files");
            foreach (ManagedAssemblyFile file in files)
                WriteFile(writer, file);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Sha256(stream.ToArray());
    }

    private static void WriteFile(Utf8JsonWriter writer, ManagedAssemblyFile file)
    {
        writer.WriteStartObject();
        writer.WriteString("path", file.Path);
        writer.WriteString("sha256", file.Sha256);
        writer.WriteNumber("size", file.Size);
        writer.WriteString("assemblyIdentity", file.AssemblyIdentity.FullName);
        writer.WriteString("mvid", file.Mvid);
        writer.WriteStartArray("references");
        foreach (ManagedAssemblyIdentity reference in file.References)
            writer.WriteStringValue(reference.FullName);
        writer.WriteEndArray();
        writer.WriteStartArray("dependencies");
        foreach (string dependency in file.Dependencies)
            writer.WriteStringValue(dependency);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static string NormalizeRelativePath(string value)
    {
        string normalized = value.Replace('\\', '/');
        if (Path.IsPathRooted(value) || normalized.Split('/').Any(part =>
                part.Length == 0 || part is "." or ".."))
            throw new InvalidDataException(
                $"managed assembly path is not relative: {value}");
        return normalized;
    }

    private static string Sha256(byte[] payload)
        => "sha256:" + Convert.ToHexString(SHA256.HashData(payload))
            .ToLowerInvariant();

    private sealed class ManagedReferenceResolver
    {
        private readonly IReadOnlyDictionary<string, ManagedAssemblyMetadata>
            _byIdentity;
        private readonly IReadOnlyDictionary<string, ManagedAssemblyMetadata[]>
            _byName;

        internal ManagedReferenceResolver(
            IEnumerable<ManagedAssemblyMetadata> inventory)
        {
            ManagedAssemblyMetadata[] files = inventory.ToArray();
            _byIdentity = files.ToDictionary(
                file => file.Identity.FullName,
                StringComparer.Ordinal);
            _byName = files
                .GroupBy(file => file.Identity.Name, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderBy(
                        file => file.Identity.FullName,
                        StringComparer.Ordinal).ToArray(),
                    StringComparer.Ordinal);
        }

        internal ManagedAssemblyMetadata Resolve(
            ManagedAssemblyIdentity requested,
            string sourcePath)
        {
            if (_byIdentity.TryGetValue(requested.FullName,
                    out ManagedAssemblyMetadata? exact))
                return exact;
            if (!_byName.TryGetValue(requested.Name,
                    out ManagedAssemblyMetadata[]? candidates))
                throw new InvalidDataException(
                    $"unresolved managed reference {requested.FullName} " +
                    $"from {sourcePath}: no simple-name candidate");
            if (candidates.Length == 1)
                return candidates[0];
            string identities = string.Join(", ", candidates.Select(
                candidate => candidate.Identity.FullName));
            throw new InvalidDataException(
                $"ambiguous managed reference {requested.FullName} " +
                $"from {sourcePath}: {identities}");
        }
    }

}
