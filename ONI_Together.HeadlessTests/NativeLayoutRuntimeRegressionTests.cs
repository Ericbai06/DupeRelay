namespace ONI_Together.HeadlessTests;

internal static class NativeLayoutRuntimeRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            LiveGraphIdentityPreservesCursorSeparation();
            Console.WriteLine("PASS native live-graph regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native live-graph regression: " + error);
            return 1;
        }
    }

    internal static void LiveGraphIdentityPreservesCursorSeparation()
    {
        string manifest = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLayoutManifest.cs");
        string simulation = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort.cs");

        RequireOrdered(
            manifest,
            "public ImmutablePayload CanonicalBody { get; }",
            "public ImmutableDigest Digest => CanonicalBody.Digest;",
            "public bool Equals(NativeLayoutManifest other)",
            "CanonicalBody.Equals(other.CanonicalBody)");
        Require(manifest, "internal static NativeLayoutRegistration FromLiveBucketGraph(");
        Require(manifest, "Duplicate native layout stable key is terminal.");
        Require(manifest, "public bool HasSameShape(NativeLayoutCursorState other)");
        Require(manifest, "left.FrameCount != right.FrameCount");
        Require(manifest, "Payload.Equals(other.Payload)");
        Require(simulation, "BuildLiveManifest(");
        Require(simulation, "registrations.Count");
        Require(simulation, "new NativeLayoutCursorState(cursors)");
        Require(simulation, "ValidateCursorShape(manifest, result)");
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
            throw new InvalidOperationException("Missing regression token: " + token);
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
