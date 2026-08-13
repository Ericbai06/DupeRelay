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
        string directory = Path.Combine(
            Path.GetTempPath(),
            "oni-checkpoint-session-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new ProductionClientAppliedCheckpointStore(
                new ProductionClientAppliedCheckpointStorePath(
                    Path.Combine(directory, "current.bin"),
                    Path.Combine(directory, "previous.bin"),
                    Path.Combine(directory, "staging.bin")));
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
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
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
            .Single(method => method.Identifier.ValueText == "CreateRuntime");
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
        byte marker)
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
            completedTick: 0,
            lastExecutedSequence: 0,
            Digest(0x43),
            commitment);
        return new ClientAppliedCheckpoint(
            identity,
            receipt,
            commitment,
            new ClientPendingJournalTail(
                commitment, commitment, Array.Empty<ImmutablePayload>()),
            revision: 1);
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

    private static InvalidOperationException Failure(string detail)
        => new("client checkpoint session contract violation: " + detail);
}
