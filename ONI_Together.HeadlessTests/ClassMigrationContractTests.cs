namespace ONI_Together.HeadlessTests;

internal static class ClassMigrationContractTests
{
    internal static void
        ProductionTopologyRequiresOperationalGenerationAssemblyBeforeRootPublication()
    {
        string topology = Source(
            "Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");

        string rootConstruction = ExtractInvocation(
            composition, "new MultiplayerPersistentRoot(");
        RequireAbsent(rootConstruction, "null");
        RequireAbsent(rootConstruction, "default");
        Require(topology, "MultiplayerPersistentRoot root");
        Require(topology,
            "Root = root ?? throw new ArgumentNullException(nameof(root));");
        RequireAbsent(topology, "Root = null");
        RequireAbsent(topology, "Root = default");
        RequireAbsent(topology, "persistent_root_dependencies_not_composed");
        RequireAbsent(composition, "persistent_root_dependencies_not_composed");
        Require(composition, "RequireOperationalAssembly(preRoot);");
        Require(composition, "generation_assembly_providers_not_composed");
        Require(composition, "owners.RequireOwnerOf(preRoot);");

        Require(topology,
            "ProductionCompositionTerminalCode.NativeRuntimeUnavailable");
        RequireOrdered(topology,
            "if (preRoot.Protocol.NativeLayout == null)",
            "ProductionCompositionTerminalCode.NativeLayoutProviderUnavailable");
        RequireOrdered(topology,
            "catch (Exception exception)",
            "ProductionCompositionTerminalCode.RootCompositionIncomplete",
            "persistent_root_composition_failed");
    }

    internal static void FreshGenesisUsesExactNativeExecutionPortInCutOrder()
    {
        string source = Source(
            "Multiplayer/Host/Simulation/FreshGenesisTickTransaction.cs");

        Require(source,
            "public ICanonicalNativeSimulationExecutionPort NativeSimulation { get; }");
        Require(source,
            "ICanonicalNativeSimulationExecutionPort nativeSimulation");
        Require(source,
            "NativeSimulation = nativeSimulation");
        RequireOrdered(source,
            "FreshGenesisTickFrames frames = CreateCommandAndStart(request);",
            "_ports.Simulator.ExecuteCommands(frames.Execution);",
            "_ports.NativeSimulation.ExecuteArmedCanonicalPlan(",
            "request.CanonicalGeneration,",
            "request.NativeStepPlan);",
            "_ports.StateHash.ComputeStateHash(",
            "frames = Complete(frames, stateHash);",
            "return new FreshGenesisTickResult(");
    }

    internal static void DlcPlannerRetainsProposalAndCommitConstraints()
    {
        string source = Source("Multiplayer/GameBridge/Dlc/DlcPlanning.cs");

        RequireOrdered(source,
            "private static void Add<TProposal, TCommit>(",
            "where TProposal : ICommandProposal",
            "where TCommit : ICommandPayload",
            "new Planner<TProposal, TCommit>(commitId, target, plan)");
        RequireOrdered(source,
            "private sealed class Planner<TProposal, TCommit>",
            ": IHostCommandPlanner<TProposal>",
            "where TProposal : ICommandProposal",
            "where TCommit : ICommandPayload");
        RequireCount(source, "where TProposal : ICommandProposal", 2);
        RequireCount(source, "where TCommit : ICommandPayload", 2);
    }

    internal static void ReleaseForbiddenMarkersIncludeDebugTools()
    {
        string source = RepositoryFile("scripts/release_forbidden_markers.txt");
        string[] markers = source.Split(
            new[] { "\r\n", "\n" },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (!markers.Contains("DebugTools", StringComparer.Ordinal))
            throw new InvalidOperationException(
                "release forbidden markers must include exact DebugTools marker");
    }

    /// <summary>
    /// The retired flat packet marker interfaces stay retired.
    /// </summary>
    /// <remarks>
    /// <c>IHostOnlyPacket</c>, <c>IClientRelayable</c>, <c>IBulkablePacket</c>,
    /// <c>ISenderBoundRelay</c>, <c>IViewportCullable</c> and
    /// <c>PacketSendMode</c> were a routing scheme carried in the Shared
    /// package: a packet declared its own direction by implementing a marker,
    /// and any layer that wanted to know asked the type system. Authority
    /// routing is now a property of the command plane, not of the packet type,
    /// and 850551e deleted all six.
    ///
    /// This is pinned rather than merely deleted because the shape invites
    /// reintroduction -- an empty marker interface is a one-line change that
    /// looks harmless in review and quietly re-splits routing across two
    /// sources of truth. The scan covers Shared and the mod tree, so a
    /// reappearance anywhere is caught rather than only in its old home.
    /// </remarks>
    internal static void RetiredPacketMarkerInterfacesStayRetired()
    {
        string root = FindRepositoryRoot();
        var offenders = new List<string>();
        foreach (string area in new[] { "Shared", "ONI_Together" })
        {
            string directory = Path.Combine(root, area);
            if (!Directory.Exists(directory)) continue;
            foreach (string path in Directory.EnumerateFiles(
                         directory, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal)
                    || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
                    continue;
                string text = File.ReadAllText(path);
                foreach (string marker in new[]
                         {
                             "IHostOnlyPacket", "IClientRelayable",
                             "IBulkablePacket", "ISenderBoundRelay",
                             "IViewportCullable", "PacketSendMode",
                         })
                {
                    if (text.Contains(marker, StringComparison.Ordinal))
                        offenders.Add(marker + " in " + path.Substring(root.Length + 1));
                }
            }
        }
        if (offenders.Count > 0)
            throw new InvalidOperationException(
                "retired flat packet marker interfaces reappeared: "
                + string.Join(", ", offenders));
    }

    private static string Source(string relativePath)
        => RepositoryFile(Path.Combine("ONI_Together", relativePath));

    private static string RepositoryFile(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("contract source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new InvalidOperationException(
            "could not locate ONI_Together repository root");
    }

    private static string ExtractInvocation(string source, string startToken)
    {
        int start = source.IndexOf(startToken, StringComparison.Ordinal);
        if (start < 0)
            throw new InvalidOperationException(
                "source contract is missing: " + startToken);
        int depth = 0;
        for (int index = start + startToken.Length - 1;
             index < source.Length;
             index++)
        {
            if (source[index] == '(')
                depth++;
            else if (source[index] == ')' && --depth == 0)
                return source.Substring(start, index - start + 1);
        }
        throw new InvalidOperationException(
            "source contract invocation is unterminated: " + startToken);
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract forbids: " + token);
    }

    private static void RequireCount(string source, string token, int expected)
    {
        int actual = source.Split(token, StringSplitOptions.None).Length - 1;
        if (actual != expected)
            throw new InvalidOperationException(
                $"source contract expected {expected} occurrences of {token}, found {actual}");
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "source contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
