namespace ONI_Together.HeadlessTests;

internal static class NativeLayoutLiveGraphContractTests
{
    internal static int RunCli()
    {
        try
        {
            LiveGraphLayoutContractsAreFailClosed();
            Console.WriteLine("PASS native live-graph layout contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native live-graph layout contract: " + error);
            return 1;
        }
    }

    internal static void LiveGraphLayoutContractsAreFailClosed()
    {
        string manifest = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutManifest.cs");
        string transition = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutTransition.cs");
        string simulation = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutRuntime.cs");

        Require(manifest, "LiveBucketGraph");
        Require(manifest, "public const int SchemaVersion = 3;");
        Require(manifest, "public const int SchemaVersion = 5;");
        Require(manifest, "internal static NativeLayoutRegistration FromLiveBucketGraph(");
        Require(manifest, "public ImmutablePayload CanonicalBody { get; }");
        Require(manifest, "public ImmutableDigest Digest => CanonicalBody.Digest;");
        Require(manifest, "private const int SchemaVersion = 2;");
        RequireOrdered(
            manifest,
            "byte[] manifestBytes = manifest.CanonicalBody.ToArray();",
            "byte[] cursorBytes = cursors.Payload.ToArray();",
            "NativeLayoutManifest.DecodeCanonical(");

        Require(simulation, "private NativeLayoutManifest BuildLiveManifest(");
        Require(simulation, "groups.Count != 5");
        Require(simulation, "<name>k__BackingField");
        Require(simulation, "FromLiveBucketGraph(");
        Require(simulation, "CaptureLiveCursorState(");
        Require(simulation, "ValidateLiveBucketLayout(");
        Require(simulation, "private const int SnapshotSchemaVersion = 5;");
        Require(simulation, "native.layout.v7");
        Require(simulation, "native.sim-step.v8");
        Require(simulation, "native.cursor-index.v7");
        Require(simulation, "native.cursor-frame.v7");
        // Observation-only: a per-process registration count cannot agree across
        // machines, and it was the sole disagreement while the simulation matched.
        Require(simulation, "ObservationContributors");
        Require(simulation, "native.cursor-time.v7");
        // The hash path must stay off the snapshot encoding: that one carries
        // the sealed manifest whole, and hashing it every tick cost 120ms of a
        // 135ms tick. The digest stands in for the body; the cursors do not.
        Require(simulation, "private const int StateHashSchemaVersion = 5;");
        Require(simulation, "byte[] manifestDigest = manifest.Digest.ToArray();");

        Require(transition, "BindLiveManifestProvider(");
        Require(transition, "RequireLiveManifestProviderLocked");
        // The joiner adopts the host layout here and is held to it in Restore,
        // after its world has spawned -- see ProductionContractTests.
        Require(transition, "_current = snapshotManifest;");
        Require(simulation, "current.RequireSameIdentity(snapshotManifest);");
        Require(transition, "Native canonical live bucket graph provider is not bound.");
        RequireAbsent(transition, "BindFreshTransaction");
        RequireAbsent(transition, "NativeLayoutProducerTransaction");
        RequireAbsent(transition, "NativeLayoutProductionSession");

        Require(runtime, "new NativeLayoutPort()");
        Require(runtime, "new NativeCanonicalSimulationStatePort(layout)");

        foreach (string source in new[] { manifest, transition, simulation, runtime })
        {
            RequireAbsent(source, "NativeLayoutProducer");
            RequireAbsent(source, "ProducerIngress");
            RequireAbsent(source, "BucketRegistration");
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing Native source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together", "ONI_Together.csproj")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Missing contract token: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Forbidden contract token: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int position = -1;
        foreach (string token in tokens)
        {
            int next = source.IndexOf(token, position + 1, StringComparison.Ordinal);
            if (next < 0)
                throw new InvalidOperationException("Missing ordered token: " + token);
            position = next;
        }
    }
}
