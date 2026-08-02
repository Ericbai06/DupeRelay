using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace ONI_Together.HeadlessTests;

internal sealed record ManagedAssemblyIdentity(
    string FullName,
    string Name,
    string Version,
    string Culture,
    string PublicKeyToken);

internal sealed record ManagedAssemblyMetadata(
    string RelativePath,
    string Sha256,
    long Size,
    ManagedAssemblyIdentity Identity,
    string Mvid,
    IReadOnlyList<ManagedAssemblyIdentity> References);

internal static class ManagedAssemblyMetadataReader
{
    internal static IReadOnlyList<ManagedAssemblyMetadata> ReadInventory(
        string resolverRoot)
    {
        string root = Path.GetFullPath(resolverRoot);
        if (!Directory.Exists(root))
            throw new InvalidDataException(
                $"resolver root does not exist: {root}");
        ManagedAssemblyMetadata[] files = Directory
            .EnumerateFiles(root, "*.dll", SearchOption.AllDirectories)
            .Select(path => Read(root, path))
            .OrderBy(file => file.RelativePath, StringComparer.Ordinal)
            .ToArray();
        RequireUnique(
            files,
            file => file.RelativePath,
            StringComparer.OrdinalIgnoreCase,
            "case-insensitive relative path");
        RequireUnique(
            files,
            file => file.Identity.FullName,
            StringComparer.Ordinal,
            "full assembly identity");
        return files;
    }

    internal static ManagedAssemblyMetadata Read(string root, string path)
    {
        using FileStream stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
            throw new InvalidDataException(
                $"resolver DLL has no managed metadata: {path}");
        MetadataReader reader = pe.GetMetadataReader();
        if (!reader.IsAssembly)
            throw new InvalidDataException(
                $"resolver DLL is not an assembly: {path}");
        AssemblyDefinition definition = reader.GetAssemblyDefinition();
        ManagedAssemblyIdentity identity = Identity(
            reader,
            reader.GetString(definition.Name),
            definition.Version,
            definition.Culture,
            definition.PublicKey,
            definition.Flags.HasFlag(AssemblyFlags.PublicKey));
        ManagedAssemblyIdentity[] references = reader.AssemblyReferences
            .Select(handle =>
            {
                AssemblyReference reference = reader.GetAssemblyReference(handle);
                return Identity(
                    reader,
                    reader.GetString(reference.Name),
                    reference.Version,
                    reference.Culture,
                    reference.PublicKeyOrToken,
                    reference.Flags.HasFlag(AssemblyFlags.PublicKey));
            })
            .OrderBy(reference => reference.FullName, StringComparer.Ordinal)
            .ToArray();
        ModuleDefinition module = reader.GetModuleDefinition();
        return new ManagedAssemblyMetadata(
            Path.GetRelativePath(root, path).Replace('\\', '/'),
            Sha256(File.ReadAllBytes(path)),
            stream.Length,
            identity,
            reader.GetGuid(module.Mvid).ToString("D").ToLowerInvariant(),
            references);
    }

    private static ManagedAssemblyIdentity Identity(
        MetadataReader reader,
        string name,
        Version version,
        StringHandle cultureHandle,
        BlobHandle keyHandle,
        bool hasPublicKey)
    {
        string culture = cultureHandle.IsNil
            ? "neutral"
            : reader.GetString(cultureHandle);
        byte[] key = keyHandle.IsNil
            ? []
            : reader.GetBlobBytes(keyHandle);
        string token = PublicKeyToken(key, hasPublicKey);
        string versionText = version.ToString();
        return new ManagedAssemblyIdentity(
            $"{name}, Version={versionText}, Culture={culture}, " +
            $"PublicKeyToken={token}",
            name,
            versionText,
            culture,
            token);
    }

    private static string PublicKeyToken(byte[] key, bool hasPublicKey)
    {
        if (key.Length == 0)
            return "null";
        byte[] token = hasPublicKey
            ? SHA1.HashData(key)[^8..].Reverse().ToArray()
            : key;
        return Convert.ToHexString(token).ToLowerInvariant();
    }

    private static void RequireUnique(
        IEnumerable<ManagedAssemblyMetadata> files,
        Func<ManagedAssemblyMetadata, string> key,
        StringComparer comparer,
        string field)
    {
        string[] duplicate = files
            .GroupBy(key, comparer)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select(file => file.RelativePath))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (duplicate.Length != 0)
            throw new InvalidDataException(
                $"resolver has duplicate {field}: {string.Join(", ", duplicate)}");
    }

    private static string Sha256(byte[] payload)
        => "sha256:" + Convert.ToHexString(SHA256.HashData(payload))
            .ToLowerInvariant();
}
