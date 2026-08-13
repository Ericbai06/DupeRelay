using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.HeadlessTests;

internal static class ClientPendingTickNoRearmTests
{
    public static int RunCli()
    {
        try
        {
            LocalCompletionHidesTheConsumedStartUntilAuthorityCommitsIt();
            Console.WriteLine("PASS client pending tick does not rearm");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client pending tick does not rearm: " + error);
            return 1;
        }
    }

    private static void LocalCompletionHidesTheConsumedStartUntilAuthorityCommitsIt()
    {
        var generation = new CanonicalEpochGeneration(7);
        var peer = new LogicalPeerId("client-peer");
        var stateHash = StableDigest.Sha256(new byte[] { 1, 2, 3 });
        JournalPrefixCommitment initial = Commitment(generation, 0);
        AppliedSimulationReceipt receipt0 = Receipt(
            peer, generation, 0, stateHash, initial);
        var ledger = new ClientPendingTickLedger(4);

        TickStartFrame start1 = Start(generation, 1);
        AuthorityFrame startFrame1 = Frame(
            AuthorityFrameKind.TickStart,
            new TickStartFrameCodec(1, 4096).Encode(start1),
            initial);
        Accepted(ledger.Admit(
            ReceivedAuthorityFrame.FromTickStart(startFrame1, start1),
            CommandExecutionMode.Live,
            receipt0));
        Ready(ledger.TryOpen(receipt0, out _, out var lease));
        Waiting(ledger.RecordLocalCompletion(lease, stateHash, out var earlyMatch));
        Require(earlyMatch == null, "a tick matched before authority completed it");

        bool exposedConsumedStart = ledger.TryPeekNextStart(receipt0, out _);

        TickCompletionFrame completion1 = Completion(
            generation, 1, stateHash, startFrame1.Commitment);
        AuthorityFrame completionFrame1 = Frame(
            AuthorityFrameKind.TickCompletion,
            new TickCompletionFrameCodec(1, 4096).Encode(completion1),
            startFrame1.Commitment);
        Accepted(ledger.Admit(
            ReceivedAuthorityFrame.FromTickCompletion(
                completionFrame1, completion1),
            CommandExecutionMode.Live,
            receipt0));
        Ready(ledger.TryMatchPending(out ClientMatchedTick matched));
        Applied(ledger.CommitMatch(matched));

        AppliedSimulationReceipt receipt1 = Receipt(
            peer, generation, 1, stateHash, completionFrame1.Commitment);
        TickStartFrame start2 = Start(generation, 2);
        AuthorityFrame startFrame2 = Frame(
            AuthorityFrameKind.TickStart,
            new TickStartFrameCodec(1, 4096).Encode(start2),
            completionFrame1.Commitment);
        Accepted(ledger.Admit(
            ReceivedAuthorityFrame.FromTickStart(startFrame2, start2),
            CommandExecutionMode.Live,
            receipt1));
        Require(ledger.TryPeekNextStart(receipt1, out ClientArmedTick next),
            "the next tick was not exposed after the prior match committed");
        Require(next.Start.Tick == 2,
            "the ledger exposed the wrong tick after the prior match committed");
        Require(!exposedConsumedStart,
            "the locally completed tick remained visible and could be armed twice");
    }

    private static TickStartFrame Start(
        CanonicalEpochGeneration generation,
        long tick)
        => new(generation, tick, 0, 1, 1,
            new CanonicalNativeStepPlan(1, 0.05f));

    private static TickCompletionFrame Completion(
        CanonicalEpochGeneration generation,
        long tick,
        ImmutableDigest stateHash,
        JournalPrefixCommitment commitment)
        => new(generation, tick, 0, stateHash, commitment, 1, 1);

    private static AppliedSimulationReceipt Receipt(
        LogicalPeerId peer,
        CanonicalEpochGeneration generation,
        long completedTick,
        ImmutableDigest stateHash,
        JournalPrefixCommitment commitment)
        => new(peer, generation, completedTick, 0, stateHash, commitment);

    private static JournalPrefixCommitment Commitment(
        CanonicalEpochGeneration generation,
        long frameOrdinal)
        => new(generation, frameOrdinal, 0,
            StableDigest.Sha256(Array.Empty<byte>()));

    private static AuthorityFrame Frame(
        AuthorityFrameKind kind,
        ImmutablePayload body,
        JournalPrefixCommitment prior)
    {
        var codec = new AuthorityFrameEnvelopeCodec(1, 4096);
        var envelope = new CanonicalAuthorityEnvelope(
            ProtocolCompatibility.Current,
            codec.SchemaVersion,
            prior.CanonicalGeneration,
            prior.FrameOrdinal + 1,
            kind,
            prior,
            prior.LastPublishedCommandSequence,
            body);
        ImmutablePayload bytes = codec.Encode(envelope);
        JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(
            prior,
            envelope.Identity,
            body,
            prior.LastPublishedCommandSequence);
        return new AuthorityFrame(envelope, bytes, commitment);
    }

    private static void Accepted(ClientStepResult result)
        => Status(ClientStepStatus.Accepted, result);

    private static void Ready(ClientStepResult result)
        => Status(ClientStepStatus.Ready, result);

    private static void Waiting(ClientStepResult result)
        => Status(ClientStepStatus.Waiting, result);

    private static void Applied(ClientStepResult result)
        => Status(ClientStepStatus.Applied, result);

    private static void Status(ClientStepStatus expected, ClientStepResult actual)
        => Require(actual.Status == expected,
            $"expected {expected}, actual {actual.Status}: {actual.Detail}");

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
