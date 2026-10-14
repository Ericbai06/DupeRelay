using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Recovery;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.HeadlessTests;

internal static class SameSessionResumeEligibilityTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS same-session resume eligibility");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL same-session resume eligibility: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        Expect(new Proof(), SameSessionResumeRefusal.None);
        Expect(new Proof { Frozen = false }, SameSessionResumeRefusal.SimulationNotFrozen);
        Expect(new Proof { Peer = new LogicalPeerId("other-peer") }, SameSessionResumeRefusal.PeerIdentityChanged);
        Expect(new Proof { Connection = Binding(2, "different-sender") }, SameSessionResumeRefusal.PeerIdentityChanged);
        Expect(new Proof { Authenticated = false }, SameSessionResumeRefusal.CarrierNotAuthenticated);
        Expect(new Proof { Connection = Binding(1) }, SameSessionResumeRefusal.CarrierNotFresh);
        Expect(new Proof { Connection = new ConnectionBinding("new", "binding-1", new ConnectionGeneration(2), "sender") }, SameSessionResumeRefusal.CarrierNotFresh);
        Expect(new Proof { Connection = new ConnectionBinding("connection-1", "new", new ConnectionGeneration(2), "sender") }, SameSessionResumeRefusal.CarrierNotFresh);
        Expect(new Proof { Authority = Frontier(generation: 2) }, SameSessionResumeRefusal.CanonicalGenerationChanged);
        Expect(new Proof { Authority = Frontier(tick: 101) }, SameSessionResumeRefusal.FrontierChanged);
        Expect(new Proof { Authority = Frontier(sequence: 6) }, SameSessionResumeRefusal.FrontierChanged);
        Expect(new Proof { Authority = Frontier(scheduler: 2) }, SameSessionResumeRefusal.FrontierChanged);
        Expect(new Proof { Authority = Frontier(random: 2) }, SameSessionResumeRefusal.FrontierChanged);
        Expect(new Proof { Authority = Frontier(prefix: 9) }, SameSessionResumeRefusal.JournalPrefixChanged);
        Expect(new Proof { Authority = Frontier(hash: 9) }, SameSessionResumeRefusal.StateHashChanged);
        // The current aggregate hash may match while dwell, navigation or
        // state-machine state is absent. Equality must remain insufficient.
        Expect(new Proof { CompleteCoverage = false }, SameSessionResumeRefusal.IncompleteStateCoverage);
        Expect(new Proof { ChainValidated = false }, SameSessionResumeRefusal.JournalTailUnavailable);
        Expect(new Proof { TailBase = Prefix(19, 7) }, SameSessionResumeRefusal.JournalTailUnavailable);
        Expect(new Proof { TailHead = Prefix(22, 8) }, SameSessionResumeRefusal.JournalTailUnavailable);
        Expect(new Proof { TailHead = Prefix(19, 7), AuthorityHead = Prefix(19, 7) }, SameSessionResumeRefusal.JournalTailUnavailable);
        Expect(new Proof { Pending = Digest(99) }, SameSessionResumeRefusal.PendingCommandsChanged);
        Expect(new Proof { Unresolved = true }, SameSessionResumeRefusal.UnresolvedLocalProposals);
        // An empty replay tail is valid when the host has not published a frame
        // since the frozen frontier; queued commands are still separately bound.
        Expect(new Proof { TailHead = Prefix(20, 7), AuthorityHead = Prefix(20, 7) }, SameSessionResumeRefusal.None);
    }

    private sealed class Proof
    {
        internal bool Frozen = true;
        internal LogicalPeerId Peer = new("peer");
        internal ConnectionBinding Connection = Binding(2);
        internal bool Authenticated = true;
        internal TickCompletionFrame Authority = Frontier();
        internal bool CompleteCoverage = true;
        internal bool ChainValidated = true;
        internal JournalPrefixCommitment TailBase = Prefix(20, 7);
        internal JournalPrefixCommitment TailHead = Prefix(22, 9);
        internal JournalPrefixCommitment AuthorityHead = Prefix(22, 9);
        internal ImmutableDigest Pending = Digest(4);
        internal bool Unresolved;

        internal SameSessionResumeEvidence Evidence() => new(new LogicalPeerId("peer"), Peer,
            Binding(1), Connection, Frontier(), Authority, Frozen, Authenticated,
            CompleteCoverage, ChainValidated, TailBase, TailHead, AuthorityHead,
            Digest(4), Pending, Unresolved);
    }

    private static TickCompletionFrame Frontier(long generation = 1, long tick = 100,
        long sequence = 5, int hash = 3, int prefix = 7, int scheduler = 1, int random = 1)
        => new(new CanonicalEpochGeneration(generation), tick, sequence, Digest(hash),
            Prefix(20, prefix, generation), scheduler, random);

    private static JournalPrefixCommitment Prefix(long ordinal, int value, long generation = 1)
        => new(new CanonicalEpochGeneration(generation), ordinal, 10, Digest(value));

    private static ConnectionBinding Binding(long generation, string sender = "sender")
        => new("connection-" + generation, "binding-" + generation,
            new ConnectionGeneration(generation), sender);

    private static ImmutableDigest Digest(int value)
    {
        var bytes = new byte[ImmutableDigest.Sha256Length];
        bytes[0] = (byte)value;
        return new ImmutableDigest(bytes);
    }

    private static void Expect(Proof proof, SameSessionResumeRefusal expected)
    {
        var actual = SameSessionResumeEligibility.Evaluate(proof.Evidence());
        if (actual != expected)
            throw new InvalidOperationException($"Resume selected {actual}, expected {expected}.");
    }
}
