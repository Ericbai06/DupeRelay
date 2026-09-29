using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class UniqueWorldLoadLifecycleContractTests
{
    internal static int RunCli()
    {
        try
        {
            UniqueLifecycleAndCanonicalSpawnFactsAreFailClosed();
            Console.WriteLine(
                "INFO lifecycle contract constructions=1, shared-injections=2, "
                + "canonical-random-branches=1, ordered-transitions=3");
            Console.WriteLine("PASS unique world-load lifecycle contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL unique world-load lifecycle contract: " + error);
            return 1;
        }
    }

    private static void UniqueLifecycleAndCanonicalSpawnFactsAreFailClosed()
    {
        string rootComposition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string ownerBundle = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs");
        string dispatchGate = Source(
            "Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs");
        string sink = Source(
            "Multiplayer/Integration/Runtime/BootstrapWorldLifecycleEventSink.cs");

        Require(CountProductionLifecycleConstructors() == 1,
            "Production graph constructs more than one world-load lifecycle state machine.");
        Require(rootComposition, "var worldLoadLifecycle = new WorldLoadLifecycleStateMachine();");
        RequireOrdered(rootComposition,
            "var worldLoadLifecycle = new WorldLoadLifecycleStateMachine();",
            "worldLoadLifecycle);",
            "var hostReloadFence = new HostWorldReloadFence(worldLoadLifecycle);");
        Require(ownerBundle, "WorldLoadLifecycleStateMachine WorldLoadLifecycle");
        Require(ownerBundle, "HostWorldReloadFence HostReloadFence");
        Require(ownerBundle, "WorldLoadLifecycle = worldLoadLifecycle");
        Require(ownerBundle, "HostReloadFence = hostReloadFence");
        Require(dispatchGate, "private readonly WorldLoadLifecycleStateMachine _lifecycle;");
        Require(dispatchGate, "WorldLoadLifecycleStateMachine lifecycle");

        Require(sink, "HostGenesisOriginRoles.IsHostGenesisOrigin");
        Require(sink, "completion.Request.Kind");
        Require(sink, "completion.Capability.Role");
        RequireOrdered(sink,
            "HostGenesisOriginRoles.IsHostGenesisOrigin(",
            "HostGenesisOriginRoles.RequireConsistentNativeShape(",
            "return _freshHostRandom");

        CanonicalReloadStillRequiresEveryOrderedTransition();
        ASecondCanonicalReloadCompletesAsItself();
    }

    private static int CountProductionLifecycleConstructors()
    {
        int count = 0;
        foreach (string path in Directory.EnumerateFiles(
                     Path.Combine(FindRepositoryRoot(), "ONI_Together/Multiplayer"),
                     "*.cs", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(path);
            count += Count(source, "new WorldLoadLifecycleStateMachine()");
        }
        return count;
    }

    private static void CanonicalReloadStillRequiresEveryOrderedTransition()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new HostWorldReloadFence(lifecycle);
        SnapshotGeneration snapshot = new SnapshotGenerationAllocator().Next();
        Require(fence.Begin(snapshot).Succeeded, "Canonical reload begin failed.");
        Require(fence.MarkWorldLoaded().Succeeded, "Canonical spawn mark failed.");
        Require(fence.BeginContinuation().Succeeded,
            "Canonical continuation begin failed.");
        Require(!lifecycle.TryCompleteContinuation(fence.Capability).Succeeded,
            "Canonical reload accepted the snapshot shortcut.");
        Require(fence.AdvanceToReloadQuorum().Succeeded,
            "Canonical reload quorum transition failed.");
        Require(fence.AdvanceToTailReplay().Succeeded,
            "Canonical reload tail transition failed.");
        Require(fence.CompleteCanonicalReload().Role
                == WorldLoadLifecycleRole.HostCanonicalReload,
            "Canonical reload did not produce a host completion fact.");
    }

    /// <summary>
    /// Hosting twice in one process has to complete as two reloads.
    /// </summary>
    /// <remarks>
    /// The fence memoised its completion for the life of the fence, and its
    /// teardown reset kept the old capability whenever the shared machine had
    /// already gone Idle without it -- which is the normal case, because the
    /// world unload resets that machine. So the second host completed as the
    /// first one: the operation generation on the completion no longer matched
    /// the world that had just spawned, the fresh-host activation was refused
    /// as "not exact" out of Game.OnSpawn, and nothing was ever armed for the
    /// genesis pump. The host sat in HostLoading with a paused world for the
    /// rest of the run.
    /// </remarks>
    private static void ASecondCanonicalReloadCompletesAsItself()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new HostWorldReloadFence(lifecycle);
        var snapshots = new SnapshotGenerationAllocator();

        WorldLoadOperationGeneration first = DriveOneCanonicalReload(
            fence, snapshots.Next());

        // The order a real teardown takes: the world unload hands the shared
        // machine back first, and the fence's own reset then finds nothing left
        // to release.
        Require(lifecycle.ResetTerminalAfterSessionTeardown().Succeeded,
            "Session teardown could not idle the world-load lifecycle.");
        // Re-pinned to the contract ResetAfterTeardown now states in its own
        // remarks: an already-Idle shared lifecycle is success, not failure.
        // The old pin demanded a non-empty failure string here, so it started
        // failing the moment that warning was silenced -- and, being reachable
        // only as a named subcommand, said nothing for the rest of the
        // acceptance. What actually has to hold is that the benign answer is
        // silent AND the fence still drops the finished operation, which the
        // two assertions after the second reload prove.
        Require(fence.ResetAfterTeardown().Length == 0,
            "An already-idle teardown reported a failure it should not have.");

        WorldLoadOperationGeneration second = DriveOneCanonicalReload(
            fence, snapshots.Next());

        Require(first != second,
            "Two canonical reloads shared one world-load operation generation.");
        Require(second == fence.Capability.OperationGeneration,
            "The second canonical reload completed as the first one.");
    }

    private static WorldLoadOperationGeneration DriveOneCanonicalReload(
        HostWorldReloadFence fence,
        SnapshotGeneration snapshot)
    {
        Require(fence.Begin(snapshot).Succeeded, "Canonical reload begin failed.");
        Require(fence.MarkWorldLoaded().Succeeded, "Canonical spawn mark failed.");
        Require(fence.BeginContinuation().Succeeded,
            "Canonical continuation begin failed.");
        Require(fence.AdvanceToReloadQuorum().Succeeded,
            "Canonical reload quorum transition failed.");
        Require(fence.AdvanceToTailReplay().Succeeded,
            "Canonical reload tail transition failed.");
        return fence.CompleteCanonicalReload().OperationGeneration;
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static int Count(string source, string token)
    {
        int count = 0;
        for (int offset = 0; ; )
        {
            int index = source.IndexOf(token, offset, StringComparison.Ordinal);
            if (index < 0) return count;
            count++;
            offset = index + token.Length;
        }
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Unique lifecycle contract is missing: " + token);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "Unique lifecycle contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
