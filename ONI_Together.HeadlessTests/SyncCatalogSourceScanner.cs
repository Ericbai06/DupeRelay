using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class SyncCatalogSourceScanner
{
    public static SyncCatalogScan Scan(
        IReadOnlyDictionary<string, string> sources,
        IReadOnlyList<SyncBuildVariant> variants)
    {
        SyncVariantInput[] inputs = variants
            .Select(variant => new SyncVariantInput(
                variant, sources, Array.Empty<string>()))
            .ToArray();
        return Scan(inputs);
    }

    public static SyncCatalogScan Scan(IReadOnlyList<SyncVariantInput> inputs)
    {
        // One Roslyn compilation over the whole production source per variant,
        // and eight variants -- measured at 89 of the headless suite's 144
        // seconds, against 4 seconds for the MSBuild evaluation that feeds it.
        // The scans share nothing, so they run concurrently.
        //
        // Concatenated in variant order rather than completion order, and that
        // is load-bearing rather than tidiness: BuildEntry reads Bootstrap off
        // group.First(), and Bootstrap is not one of the fields Identity groups
        // by. Two candidates that differ only there therefore resolve by
        // position, so completion order would make the catalog -- and the
        // fingerprints pinned against it -- vary run to run.
        var perVariant = new List<SyncEntryCandidate>[inputs.Count];
        var perVariantErrors = new List<SurfaceError>[inputs.Count];
        Parallel.For(0, inputs.Count, index =>
        {
            var scanned = new List<SyncEntryCandidate>();
            var failures = new List<SurfaceError>();
            ScanVariant(inputs[index], scanned, failures);
            perVariant[index] = scanned;
            perVariantErrors[index] = failures;
        });
        var candidates = new List<SyncEntryCandidate>();
        var errors = new List<SurfaceError>();
        for (int index = 0; index < inputs.Count; index++)
        {
            candidates.AddRange(perVariant[index]);
            errors.AddRange(perVariantErrors[index]);
        }

        SyncEntry[] entries = candidates
            .GroupBy(Identity)
            .Select(BuildEntry)
            .OrderBy(entry => entry.Kind)
            .ThenBy(entry => entry.FullyQualifiedSymbol, StringComparer.Ordinal)
            .ThenBy(entry => entry.ResolvedTargetSignature, StringComparer.Ordinal)
            .ThenBy(entry => entry.Bootstrap, StringComparer.Ordinal)
            .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            .ToArray();
        return new SyncCatalogScan(entries, DeduplicateErrors(errors));
    }

    private static void ScanVariant(
        SyncVariantInput input,
        ICollection<SyncEntryCandidate> candidates,
        ICollection<SurfaceError> errors)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default
            .WithPreprocessorSymbols(input.Variant.Symbols);
        SyntaxTree[] trees = input.Sources
            .OrderBy(source => source.Key, StringComparer.Ordinal)
            .Select(source => CSharpSyntaxTree.ParseText(
                source.Value, parseOptions, source.Key))
            .ToArray();
        CSharpCompilation compilation = CSharpCompilation.Create(
            $"SyncCatalog-{input.Variant.Configuration}-{input.Variant.Platform}",
            trees,
            BuildReferences(input, errors),
            // Match the repository build option in Directory.Build.props.
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
                .WithMetadataImportOptions(MetadataImportOptions.All));

        AddCompilationErrors(compilation, input.Variant, errors);
        CatalogPacketRegistrationExtractor.Extract(
            compilation, input.Variant, trees, candidates);
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (SyntaxTree tree in trees)
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            var context = new CatalogExtractionContext(
                model, input.Variant, candidates, occurrences,
                CatalogSourceClassification.FromPath(tree.FilePath));
            CatalogHarmonyExtractor.Extract(context, tree);
            CatalogInvocationExtractor.Extract(context, tree);
        }
    }

    private static IEnumerable<MetadataReference> BuildReferences(
        SyncVariantInput input,
        ICollection<SurfaceError> errors)
    {
        var references = new Dictionary<string, MetadataReference>(
            StringComparer.OrdinalIgnoreCase);
        foreach (string path in input.MetadataReferences
                     .Distinct(StringComparer.Ordinal)
                     .Order(StringComparer.Ordinal))
            AddMetadataReference(path, input.Variant, references, errors);

        if (references.Count > 0)
            return references.Values;
        foreach (MetadataReference reference in SyncSurfaceScanner.PlatformReferences())
        {
            string? path = reference.Display;
            if (!string.IsNullOrWhiteSpace(path))
                references.TryAdd(Path.GetFileName(path), reference);
        }
        return references.Values;
    }

    private static void AddMetadataReference(
        string path,
        SyncBuildVariant variant,
        IDictionary<string, MetadataReference> references,
        ICollection<SurfaceError> errors)
    {
        string canonical = Path.GetFullPath(path);
        if (!File.Exists(canonical))
        {
            errors.Add(new SurfaceError(
                "catalog_metadata_reference_missing", $"{variant.Key}:{canonical}"));
            return;
        }
        try
        {
            references.TryAdd(
                Path.GetFileName(canonical),
                ReferenceForFile(canonical));
        }
        catch (Exception error) when (error is IOException or BadImageFormatException or
                                     UnauthorizedAccessException)
        {
            errors.Add(new SurfaceError(
                "catalog_metadata_reference_invalid",
                $"{variant.Key}:{canonical}:{error.Message}"));
        }
    }

    /// <summary>
    /// One metadata reference per file for the life of the process.
    /// </summary>
    /// <remarks>
    /// Same reason as SyncSurfaceScanner.PlatformReferences: the metadata
    /// behind a file reference is finalizable, and a scan that builds its own
    /// and drops them lets the collector unmap a PE image a later compilation
    /// is still binding against. Roslyn reports that as a bare
    /// NullReferenceException from inside its metadata reader, which is
    /// indistinguishable from a real contract failure.
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, MetadataReference> FileReferences = new(StringComparer.Ordinal);

    private static MetadataReference ReferenceForFile(string canonical)
        => FileReferences.GetOrAdd(
            canonical, path => MetadataReference.CreateFromFile(path));

    private static void AddCompilationErrors(
        CSharpCompilation compilation,
        SyncBuildVariant variant,
        ICollection<SurfaceError> errors)
    {
        foreach (Diagnostic diagnostic in compilation.GetDiagnostics()
                     .Where(item => item.Severity == DiagnosticSeverity.Error))
        {
            string subject = $"{variant.Key}:{diagnostic.Id}:{diagnostic.GetMessage()}";
            errors.Add(new SurfaceError("catalog_compilation_error", subject));
        }
    }

    private static string Identity(SyncEntryCandidate candidate)
    {
        return string.Join("\n",
            candidate.Kind,
            Normalize(candidate.FullyQualifiedSymbol),
            Normalize(candidate.ResolvedTargetSignature),
            Normalize(candidate.Callsite),
            candidate.Status);
    }

    private static SyncEntry BuildEntry(IGrouping<string, SyncEntryCandidate> group)
    {
        SyncEntryCandidate first = group.First();
        SyncBuildVariant[] variants = group
            .Select(candidate => candidate.Variant)
            .GroupBy(variant => variant.Key, StringComparer.Ordinal)
            .Select(variantGroup => variantGroup.First())
            .OrderBy(variant => variant.Key, StringComparer.Ordinal)
            .ToArray();
        return new SyncEntry(
            StableId(group.Key),
            first.Kind,
            Normalize(first.FullyQualifiedSymbol),
            Normalize(first.ResolvedTargetSignature),
            Normalize(first.Bootstrap),
            variants,
            first.Status);
    }

    private static string StableId(string identity)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        string prefix = Convert.ToHexString(digest.AsSpan(0, 12)).ToLowerInvariant();
        return $"sync:{prefix}";
    }

    internal static string Normalize(string value)
    {
        return string.Join(" ", value.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries));
    }

    private static SurfaceError[] DeduplicateErrors(IEnumerable<SurfaceError> errors)
    {
        return errors
            .Distinct()
            .OrderBy(error => error.Code, StringComparer.Ordinal)
            .ThenBy(error => error.Subject, StringComparer.Ordinal)
            .ToArray();
    }
}
