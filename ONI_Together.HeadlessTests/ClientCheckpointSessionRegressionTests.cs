using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class ClientCheckpointSessionRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            ForeignCheckpointDoesNotBlockNewSessionCommit();
            InMemoryStoreCasLadderIsExact();
            ReconnectRestoresPendingTailBeforeCoordinatorConstruction();
            Console.WriteLine("PASS client checkpoint session regressions");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client checkpoint session regressions: " + error);
            return 1;
        }
    }

    private static void ForeignCheckpointDoesNotBlockNewSessionCommit()
    {
        var store = new InMemoryClientAppliedCheckpointStore();
        ClientAppliedCheckpoint previous = Checkpoint("snapshot.previous", 0x11);
        ClientAppliedCheckpoint current = Checkpoint("snapshot.current", 0x27);

        ClientCheckpointCommitResult seeded = store.Commit(0, previous);
        RequireEqual(ClientCheckpointCommitStatus.Committed, seeded.Status,
            "previous session seed status");
        store.DiscardForeign(current.Identity);
        ClientCheckpointCommitResult committed = store.Commit(0, current);

        RequireEqual(ClientCheckpointCommitStatus.Committed, committed.Status,
            "new session commit status");
        Require(committed.Checkpoint.ExactlyEquals(current),
            "new session checkpoint bytes were not retained");
    }

    /// <summary>
    /// Drives the store's CAS ladder rung by rung.
    /// </summary>
    /// <remarks>
    /// While the store wrote files, the only affordable way to pin this
    /// ladder was to grep its source for the order of the branches. In memory
    /// the whole thing runs in microseconds, so the rejections and the state
    /// they leave behind can be asserted for real.
    /// </remarks>
    private static void InMemoryStoreCasLadderIsExact()
    {
        var store = new InMemoryClientAppliedCheckpointStore();
        ClientAppliedCheckpoint first = Checkpoint("snapshot.live", 0x31, revision: 1);
        ClientAppliedCheckpoint second = Checkpoint("snapshot.live", 0x31, revision: 2);
        ClientAppliedCheckpoint third = Checkpoint("snapshot.live", 0x31, revision: 3);
        ClientAppliedCheckpoint foreign = Checkpoint("snapshot.other", 0x31, revision: 4);

        RequireEqual(ClientCheckpointCommitStatus.Committed,
            store.Commit(0, first).Status, "revision 1 commit status");
        RequireEqual(ClientCheckpointCommitStatus.Committed,
            store.Commit(1, second).Status, "revision 2 commit status");
        RequireEqual(ClientCheckpointCommitStatus.Committed,
            store.Commit(2, third).Status, "revision 3 commit status");

        ClientCheckpointCommitResult repeated = store.Commit(
            2, Checkpoint("snapshot.live", 0x31, revision: 3));
        RequireEqual(ClientCheckpointCommitStatus.AlreadyCommitted, repeated.Status,
            "re-committing the stored checkpoint status");
        Require(repeated.Checkpoint.ExactlyEquals(third),
            "AlreadyCommitted did not return the stored checkpoint");

        RequireEqual(ClientCheckpointCommitStatus.Rejected,
            store.Commit(2, Checkpoint("snapshot.live", 0x31, revision: 3, completedTick: 1)).Status,
            "a repeated revision with a different applied tick");
        RequireEqual(ClientCheckpointCommitStatus.Rejected,
            store.Commit(2, Checkpoint("snapshot.live", 0x31, revision: 3, stateMarker: 0x44)).Status,
            "a repeated revision with a different applied state hash");

        ClientCheckpointCommitResult staleRevision = store.Commit(
            0, Checkpoint("snapshot.live", 0x31, revision: 1));
        RequireEqual(ClientCheckpointCommitStatus.Rejected, staleRevision.Status,
            "stale revision commit status");
        RequireEqual("Client checkpoint revision CAS failed.", staleRevision.Detail,
            "stale revision rejection detail");

        ClientCheckpointCommitResult skippedRevision = store.Commit(
            3, Checkpoint("snapshot.live", 0x31, revision: 5));
        RequireEqual(ClientCheckpointCommitStatus.Rejected, skippedRevision.Status,
            "skipped revision commit status");
        RequireEqual("Client checkpoint revision must advance exactly once.",
            skippedRevision.Detail, "skipped revision rejection detail");

        ClientCheckpointCommitResult foreignIdentity = store.Commit(3, foreign);
        RequireEqual(ClientCheckpointCommitStatus.Rejected, foreignIdentity.Status,
            "foreign identity commit status");
        RequireEqual("Client checkpoint identity CAS failed.", foreignIdentity.Detail,
            "foreign identity rejection detail");

        ClientCheckpointReadResult afterRejections = store.Read(third.Identity);
        Require(afterRejections.Found, "a rejected commit dropped the checkpoint");
        Require(afterRejections.Checkpoint.ExactlyEquals(third),
            "a rejected commit replaced the stored checkpoint");

        RequireThrows(() => store.Clear(foreign.Identity),
            "clearing under a foreign identity");
        Require(store.Read(third.Identity).Found,
            "a refused clear dropped the checkpoint");

        store.Clear(third.Identity);
        Require(!store.Read(third.Identity).Found,
            "the checkpoint survived its own clear");
        RequireEqual(ClientCheckpointCommitStatus.Rejected,
            store.Commit(3, third).Status,
            "committing over a cleared store status");
    }

    private static void ReconnectRestoresPendingTailBeforeCoordinatorConstruction()
    {
        string source = Source("Multiplayer/Client/ClientSessionFactory.cs");
        TypeDeclarationSyntax factory = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "ClientSessionRuntimeFactory");
        MethodDeclarationSyntax create = factory.Members
            .OfType<MethodDeclarationSyntax>()
            // CreateBoundRuntime, not CreateRuntime: CreateRuntime is now the
            // one-line guard that takes the process-lived control-execution
            // slot and hands it back if anything below throws. The ordering
            // this pins is unchanged and still lives in one method.
            .Single(method => method.Identifier.ValueText == "CreateBoundRuntime");
        InvocationExpressionSyntax[] calls = create.DescendantNodes()
            .OfType<InvocationExpressionSyntax>().ToArray();
        int restore = Array.FindIndex(calls,
            call => CalledMethod(call) == "RestoreExact");
        int coordinator = Array.FindIndex(calls,
            call => call.Expression.ToString().Contains(
                "ClientAppliedCheckpointCoordinator", StringComparison.Ordinal));
        if (coordinator < 0)
        {
            coordinator = create.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Select((creation, index) => (creation, index))
                .Where(item => item.creation.Type.ToString()
                    .EndsWith("ClientAppliedCheckpointCoordinator",
                        StringComparison.Ordinal))
                .Select(item => item.index)
                .DefaultIfEmpty(-1).Single();
        }
        Require(restore >= 0,
            "CreateLiveRebind does not restore a nonempty pending journal tail");
        string method = create.ToFullString();
        Require(method.IndexOf("RestoreExact", StringComparison.Ordinal)
                < method.IndexOf("new ClientAppliedCheckpointCoordinator",
                    StringComparison.Ordinal),
            "pending journal tail is restored after coordinator construction");
        Require(method.Contains(
                "InitialCheckpoint.PendingJournalTail.BaseCommitment",
                StringComparison.Ordinal),
            "reconnect cursor does not start at the pending tail base");
    }

    private static string CalledMethod(InvocationExpressionSyntax call)
        => call.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => string.Empty,
        };

    private static ClientAppliedCheckpoint Checkpoint(
        string snapshotId,
        byte marker,
        long revision = 1,
        long completedTick = 0,
        byte stateMarker = 0x43)
    {
        var generation = new CanonicalEpochGeneration(1);
        var peer = new LogicalPeerId("client-7");
        ImmutableDigest prefix = Digest(marker);
        var commitment = new JournalPrefixCommitment(
            generation, frameOrdinal: 0, lastPublishedCommandSequence: 0, prefix);
        var identity = new ClientAppliedCheckpointIdentity(
            peer,
            generation,
            snapshotId,
            new ProposalRegistryFingerprint(Digest(0x41)),
            new SyncRegistryFingerprint(Digest(0x42)),
            commitment);
        var receipt = new AppliedSimulationReceipt(
            peer,
            generation,
            completedTick,
            lastExecutedSequence: 0,
            Digest(stateMarker),
            commitment);
        return new ClientAppliedCheckpoint(
            identity,
            receipt,
            commitment,
            new ClientPendingJournalTail(
                commitment, commitment, Array.Empty<ImmutablePayload>()),
            revision);
    }

    private static ImmutableDigest Digest(byte marker)
        => StableDigest.Sha256(new[] { marker, (byte)(marker ^ 0xa5) });

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path)) throw Failure("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "ONI_Together.sln")))
                return current.FullName;
        }
        throw Failure("repository root was not found");
    }

    private static void RequireEqual<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw Failure(label + $": expected={expected}; actual={actual}");
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }

    private static void RequireThrows(Action action, string label)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw Failure(label + " was accepted instead of throwing");
    }

    private static InvalidOperationException Failure(string detail)
        => new("client checkpoint session contract violation: " + detail);
}
