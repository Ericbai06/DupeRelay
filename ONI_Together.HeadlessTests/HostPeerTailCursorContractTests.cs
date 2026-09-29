using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the one writer of the Tail Accepted Cursor to the egress path it
/// belongs to.
/// </summary>
/// <remarks>
/// The cursor is the host's record of which journal frames a peer's internal
/// outbox has taken responsibility for (rwmt 03/05/06). Its writers --
/// <c>HostPeerAuthorityLeaseLedger.RecordTailAccepted</c> and
/// <c>HostPeerAuthorityLease.WithTail</c> -- had no caller at all, so after
/// admission the cursor stayed pinned at the snapshot anchor for the rest of
/// the session while the journal ran hundreds of frames ahead of it. Everything
/// that reads it -- the applied-receipt frontier, the Ready proof equality, and
/// the tail persisted into <c>HostAuthorityReplaySeed</c> -- was reading a fact
/// that stopped being true the moment a peer went Live.
///
/// Two halves have to stay connected, and each is pinned separately below: the
/// ledger has to move the cursor, and the publish paths have to call it.
/// </remarks>
internal static class HostPeerTailCursorContractTests
{
    private const int Schema = 1;
    private const int MaximumFrameBytes = 4096;

    internal static int RunCli()
    {
        try
        {
            ReadyCommitStampsTheCursorOnTheJournalHead();
            LiveEgressAdvancesTheCursorOneFrameAtATime();
            ASkippedPeerKeepsItsCursorWhereItWas();
            AGapInTheEgressStreamIsRefused();
            PublishPathsRecordTheTailAfterTheAppend();
            Console.WriteLine("PASS host peer tail accepted cursor contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host peer tail accepted cursor contract: " + error);
            return 1;
        }
    }

    /// <summary>
    /// A joiner is admitted with its cursor at the snapshot anchor, because at
    /// that moment it has been given the snapshot and nothing past it. Ready
    /// commit stamps that cursor on the journal head, so the very next frame it
    /// is sent is head + 1.
    /// </summary>
    /// <remarks>
    /// The stamp is an assertion about a hand-over, not the hand-over itself,
    /// and it is unconditional: the ledger will jump a cursor forward over
    /// frames nobody sent that peer. It used to be safe because the snapshot
    /// transfer carries the journal backlog after the anchor and the host holds
    /// its ticks for the whole join, and ticks were the only appender. The
    /// canonical join point appends outside a tick, so what makes the assertion
    /// true is now <c>HostAuthorityCoordinator.ReserveJoinCatchUpUnderGate</c>,
    /// pinned by JoinCatchUpContinuityContractTests. This test still checks the
    /// stamp; it does not check the delivery, and must not be read as if it did.
    /// </remarks>
    private static void ReadyCommitStampsTheCursorOnTheJournalHead()
    {
        Fixture fixture = Fixture.AdmittedAtAnchor(backlogFrames: 3);

        Require(
            Ordinal(fixture.ReadTail()) == fixture.Anchor.FrameOrdinal,
            "admission did not leave the cursor on the snapshot anchor");

        fixture.CommitReady();

        Require(
            fixture.ReadTail().Equals(fixture.Head),
            "Ready commit did not stamp the tail cursor on the journal head");
        Require(
            fixture.ContainsAccepted(fixture.Head),
            "the stamped head was not recorded as an accepted commitment");
    }

    private static void LiveEgressAdvancesTheCursorOneFrameAtATime()
    {
        Fixture fixture = Fixture.AdmittedAtAnchor(backlogFrames: 2);
        fixture.CommitReady();

        AuthorityFrame first = fixture.AppendFrame();
        fixture.RecordTailAccepted(fixture.FreezeLiveEgress(), first);
        Require(
            fixture.ReadTail().Equals(first.Commitment),
            "the cursor did not follow the first live frame");

        AuthorityFrame second = fixture.AppendFrame();
        fixture.RecordTailAccepted(fixture.FreezeLiveEgress(), second);
        Require(
            fixture.ReadTail().Equals(second.Commitment),
            "the cursor did not follow the second live frame");
        Require(
            fixture.ContainsAccepted(first.Commitment)
                && fixture.ContainsAccepted(second.Commitment),
            "the accepted-commitment record did not follow the cursor");
    }

    /// <summary>
    /// The claims handed to the ledger are the ones the egress transaction
    /// retained, not the ones it was offered: a peer whose transport no longer
    /// resolves is skipped and was never given the frame, so its cursor must
    /// not claim it.
    /// </summary>
    private static void ASkippedPeerKeepsItsCursorWhereItWas()
    {
        Fixture fixture = Fixture.AdmittedAtAnchor(backlogFrames: 1);
        fixture.CommitReady();
        JournalPrefixCommitment before = fixture.ReadTail();

        AuthorityFrame skipped = fixture.AppendFrame();
        fixture.RecordTailAccepted(
            Array.Empty<AuthorityEgressLeaseClaim>(), skipped);

        Require(
            fixture.ReadTail().Equals(before),
            "a frame no outbox retained still advanced a peer cursor");
    }

    private static void AGapInTheEgressStreamIsRefused()
    {
        Fixture fixture = Fixture.AdmittedAtAnchor(backlogFrames: 1);
        fixture.CommitReady();
        fixture.AppendFrame();
        AuthorityFrame afterTheGap = fixture.AppendFrame();

        try
        {
            fixture.RecordTailAccepted(
                fixture.FreezeLiveEgress(), afterTheGap);
        }
        catch (HostAuthorityTerminalException)
        {
            return;
        }
        throw new InvalidOperationException(
            "the cursor skipped a journal frame without a terminal refusal");
    }

    /// <summary>
    /// The ledger moving the cursor is worth nothing if nothing calls it. Both
    /// publish paths append first -- the append is the canonical publication --
    /// and only then record the tail and commit the outbox, which is the order
    /// rwmt 05 fixes.
    /// </summary>
    private static void PublishPathsRecordTheTailAfterTheAppend()
    {
        string coordinator = Type(
            Source("Multiplayer/Host/HostAuthorityCoordinator.cs"),
            "HostAuthorityCoordinator");
        string publish = Method(coordinator, "Publish", parameterCount: 2);
        RequireOrdered(publish,
            "_leases.FreezeLiveEgress();",
            "_egress.Reserve(",
            "_journal.Append(submission);",
            "afterAppend();",
            "_leases.RecordTailAccepted(",
            "prepared.Request.FrozenRemoteLiveLeases,",
            "submission.Frame);",
            "_egress.CommitResponsibilityUnderGate(prepared)");

        string commit = Type(
            Source("Multiplayer/Host/HostAuthorityCommandCommit.cs"),
            "HostAuthorityCoordinator");
        string plan = Method(commit, "PublishCommandPlan");
        RequireOrdered(plan,
            "_journal.Append(submissions[index]);",
            "planReservations.CommitAfterJournalAppend();",
            "_leases.RecordTailAccepted(",
            "_egress.CommitResponsibilityUnderGate(reservations[index])");

        string ledger = Type(
            Source("Multiplayer/Host/Joining/HostPeerAuthorityLeaseLedger.cs"),
            "HostPeerAuthorityLeaseLedger");
        RequireOrdered(Method(ledger, "CommitReady"),
            "HostPeerLeaseStage.Live",
            ".WithTail(new TailAcceptedCursor(",
            "journalHead)",
            "_accepted[live.Peer][journalHead.FrameOrdinal] = journalHead;");
    }

    private sealed class Fixture
    {
        private static readonly CanonicalEpochGeneration Generation = new(11);
        private static readonly ImmutableDigest StateHash =
            StableDigest.Sha256(new byte[] { 9, 9, 9 });

        private readonly object _ledger;
        private readonly LogicalPeerId _peer;
        private readonly ReadyHandoffProof _proof;
        private readonly ReadyHandoffRevision _revision = new(1);
        private readonly ReadyCommitToken _token =
            new(new ImmutablePayload(new byte[] { 0x54, 0x4b, 0x4e }));

        internal JournalPrefixCommitment Anchor { get; }
        internal JournalPrefixCommitment Head { get; private set; }

        private Fixture(
            object ledger,
            LogicalPeerId peer,
            ReadyHandoffProof proof,
            JournalPrefixCommitment anchor,
            JournalPrefixCommitment head)
        {
            _ledger = ledger;
            _peer = peer;
            _proof = proof;
            Anchor = anchor;
            Head = head;
        }

        /// <summary>
        /// A peer admitted exactly the way SessionAdmissionService admits one:
        /// a Loading lease whose cursor sits on the snapshot anchor while the
        /// journal head is already <paramref name="backlogFrames"/> ahead.
        /// </summary>
        internal static Fixture AdmittedAtAnchor(int backlogFrames)
        {
            var peer = new LogicalPeerId("sender-joiner");
            var binding = new ConnectionBinding(
                "connection-joiner",
                "binding-joiner",
                new ConnectionGeneration(4),
                "sender-joiner");
            var revision = new PeerLeaseRevision(1);
            var readyBinding = new ReadyHandoffBinding(
                LeaseBinding.FromTrustedConnection(binding),
                revision,
                "capability-joiner",
                "barrier-joiner",
                "tail-joiner");
            JournalPrefixCommitment anchor = new(
                Generation, 1, 0, StableDigest.Sha256(new byte[] { 1 }));
            var receipt = new AppliedSimulationReceipt(
                peer, Generation, 1, 0, StateHash, anchor);
            var cursor = new TailAcceptedCursor(peer, revision, anchor);

            object ledger = CreateInternal(
                "ONI_Together.Multiplayer.Host.Joining.HostPeerAuthorityLeaseLedger");
            object lease = CreateInternal(
                "ONI_Together.Multiplayer.Host.Joining.HostPeerAuthorityLease",
                peer, binding, revision, readyBinding, cursor, receipt,
                null!, LeaseStage("Loading"));
            Invoke(ledger, "AttachAuthenticatedPeer", lease);

            JournalPrefixCommitment head = anchor;
            for (int index = 0; index < backlogFrames; index++)
                head = NextFrame(head).Commitment;

            var proof = new ReadyHandoffProof(
                peer, readyBinding, "snapshot-joiner", receipt, anchor);
            return new Fixture(ledger, peer, proof, anchor, head);
        }

        internal void CommitReady()
        {
            Invoke(_ledger, "ReserveReady", _proof, _revision, _token);
            Invoke(
                _ledger,
                "AcknowledgeReady",
                new ReadyPreparedAck(_proof, _revision, _token));
            MethodInfo commit = Ledger().GetMethods(
                    BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(method => method.Name == "CommitReady");
            InvokeExact(
                commit, _ledger, _proof, _revision, _token, Head);
        }

        internal AuthorityFrame AppendFrame()
        {
            AuthorityFrame frame = NextFrame(Head);
            Head = frame.Commitment;
            return frame;
        }

        internal IReadOnlyList<AuthorityEgressLeaseClaim> FreezeLiveEgress()
            => (IReadOnlyList<AuthorityEgressLeaseClaim>)Invoke(
                _ledger, "FreezeLiveEgress")!;

        internal void RecordTailAccepted(
            IReadOnlyList<AuthorityEgressLeaseClaim> claims,
            AuthorityFrame frame)
        {
            MethodInfo record = Ledger().GetMethods(
                    BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(method => method.Name == "RecordTailAccepted"
                    && method.GetParameters()[0].ParameterType
                        != typeof(AuthorityEgressLeaseClaim));
            InvokeExact(record, _ledger, claims, frame);
        }

        internal JournalPrefixCommitment ReadTail()
        {
            object lease = Invoke(_ledger, "Read", _peer)!;
            var cursor = (TailAcceptedCursor)Property(lease, "TailAccepted");
            return cursor.Commitment;
        }

        internal bool ContainsAccepted(JournalPrefixCommitment commitment)
            => (bool)Invoke(_ledger, "ContainsAccepted", _peer, commitment)!;

        private Type Ledger() => _ledger.GetType();

        private static AuthorityFrame NextFrame(JournalPrefixCommitment prior)
        {
            var codec = new AuthorityFrameEnvelopeCodec(
                Schema, MaximumFrameBytes);
            var body = new ImmutablePayload(
                BitConverter.GetBytes(prior.FrameOrdinal + 1));
            var envelope = new CanonicalAuthorityEnvelope(
                ProtocolCompatibility.Current,
                codec.SchemaVersion,
                prior.CanonicalGeneration,
                prior.FrameOrdinal + 1,
                AuthorityFrameKind.TickStart,
                prior,
                prior.LastPublishedCommandSequence,
                body);
            return new AuthorityFrame(
                envelope,
                codec.Encode(envelope),
                JournalCommitmentCodec.Append(
                    prior,
                    envelope.Identity,
                    body,
                    prior.LastPublishedCommandSequence));
        }

        private static object LeaseStage(string name)
            => Enum.Parse(typeof(HostPeerLeaseStage), name);
    }

    private static long Ordinal(JournalPrefixCommitment commitment)
        => commitment.FrameOrdinal;

    private static Type ProductionType(string typeName)
        => typeof(AuthorityEgressRequest).Assembly.GetType(typeName)
            ?? throw new InvalidOperationException(
                "Missing production type " + typeName);

    private static object CreateInternal(string typeName, params object[] arguments)
        => Activator.CreateInstance(
                ProductionType(typeName),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: arguments,
                culture: null)
            ?? throw new InvalidOperationException("Could not construct " + typeName);

    private static object? Invoke(
        object target, string methodName, params object[] arguments)
    {
        MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "Missing production method " + methodName);
        return InvokeExact(method, target, arguments);
    }

    private static object? InvokeExact(
        MethodInfo method, object target, params object?[] arguments)
    {
        try
        {
            return method.Invoke(target, arguments);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static object Property(object target, string propertyName)
        => target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetValue(target)
            ?? throw new InvalidOperationException(
                "Missing production property " + propertyName);

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Method(
        string type, string methodName, int? parameterCount = null)
        => CSharpSyntaxTree.ParseText(type).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>().Single()
            .Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName
                && (!parameterCount.HasValue
                    || node.ParameterList.Parameters.Count == parameterCount.Value))
            .ToFullString();

    private static void RequireOrdered(string body, params string[] fragments)
    {
        int cursor = 0;
        foreach (string fragment in fragments)
        {
            int index = body.IndexOf(fragment, cursor, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "tail cursor contract is missing or out of order: " + fragment);
            cursor = index + fragment.Length;
        }
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in
                 new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "Shared"))
                    && Directory.Exists(
                        Path.Combine(current.FullName, "ONI_Together")))
                    return current.FullName;
            }
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found");
    }
}
