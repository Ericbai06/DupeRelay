namespace ONI_Together.HeadlessTests;

/// <summary>
/// The one scan of the real ONI project, shared by every check that needs it.
/// </summary>
/// <remarks>
/// Loading the project across all eight build variants and scanning the catalog
/// costs about ninety seconds: eight MSBuild evaluations, then eight Roslyn
/// compilations over the whole production source. Two checks --
/// ProductionCatalogCommandTests.ActualOniProjectCatalogAudit and
/// SyncCatalogClassificationTests.ActualOniCatalogStatusClassification -- were
/// each paying it in full for byte-identical inputs, which was 186 of the
/// headless suite's 236 seconds. They assert different things about the same
/// catalog, so the scan is shared and the assertions are not.
///
/// Keyed on the inputs rather than memoised on first call. A check that scans a
/// different project, a different game-libs folder or a different variant set
/// must not silently receive this one's answer -- that would be a green test
/// measuring something it never asked for, which this repository has paid for
/// more than once. A different key recomputes.
/// </remarks>
internal static class ActualOniCatalogFixture
{
    private static readonly object Gate = new();
    private static string? _key;
    private static IReadOnlyList<SyncVariantInput>? _inputs;
    private static SyncCatalogScan? _catalog;

    internal static (IReadOnlyList<SyncVariantInput> Inputs, SyncCatalogScan Catalog)
        Load(string projectPath, SyncBuildVariant[] variants, string gameLibsFolder)
    {
        string key = KeyFor(projectPath, variants, gameLibsFolder);
        lock (Gate)
        {
            if (!string.Equals(_key, key, StringComparison.Ordinal))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                IReadOnlyList<SyncVariantInput> inputs = SyncMsBuildProjectLoader.Load(
                    projectPath, variants, new Dictionary<string, string>
                    {
                        ["GameLibsFolder"] = gameLibsFolder
                    });
                long loaded = clock.ElapsedMilliseconds;
                _catalog = SyncSurfaceScanner.ScanCatalogVariants(inputs);
                // Printed because this one scan is the headless suite's single
                // largest cost and the split decides what is worth optimising:
                // MSBuild evaluation is per variant, the Roslyn scan is per
                // variant over the whole production source.
                Console.WriteLine(
                    $"      [catalog] {variants.Length} variants: msbuild {loaded}ms, "
                    + $"scan {clock.ElapsedMilliseconds - loaded}ms");
                _inputs = inputs;
                _key = key;
            }
            return (_inputs!, _catalog!);
        }
    }

    /// <summary>
    /// Everything the scan's result depends on, in a stable order.
    /// </summary>
    /// <remarks>
    /// Symbols are sorted because a variant carries them as a set, whose
    /// enumeration order is not part of its meaning: two arrays naming the same
    /// symbols must produce one key. Separators are printable and cannot occur
    /// in a path, a configuration or a preprocessor symbol, so no two distinct
    /// inputs can be spelled into the same string.
    /// </remarks>
    private static string KeyFor(
        string projectPath, SyncBuildVariant[] variants, string gameLibsFolder)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(projectPath).Append(" >> ").Append(gameLibsFolder);
        foreach (SyncBuildVariant variant in variants)
        {
            builder.Append(" | ").Append(variant.Key);
            foreach (string symbol in variant.Symbols.OrderBy(
                         symbol => symbol, StringComparer.Ordinal))
                builder.Append(' ').Append(symbol);
        }
        return builder.ToString();
    }
}
