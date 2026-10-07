using System.Reflection;
using System.Runtime.ExceptionServices;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Journal;

namespace ONI_Together.HeadlessTests;

internal static class JournalQueryPerformanceTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS journal direct queries, isolated tails and restore boundaries");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL journal query regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        foreach (long initial in new[] { 0L, 73L, long.MaxValue - 4 })
        {
            var journal = new Probe(initial);
            Require(journal.Contains(journal.Initial), "empty journal lost its initial commitment");
            Require(journal.ReadTail(initial).Count == 0, "empty journal returned frames");
            Throws<ArgumentNullException>(() => journal.Contains(null!));
            Throws<ArgumentOutOfRangeException>(() => journal.ReadTail(-1));
            if (initial < long.MaxValue)
                Throws<ArgumentOutOfRangeException>(() => journal.ReadTail(initial + 1));
            journal.AppendTick();
            journal.AppendTick();
            IReadOnlyList<AuthorityFrame> all = journal.ReadTail(0);
            Require(all.Count == 4 && all.Select(frame => frame.FrameOrdinal)
                .SequenceEqual(Enumerable.Range(1, 4).Select(offset => initial + offset)),
                "nonzero journal origin or near-limit ordinal was indexed incorrectly");
            foreach (AuthorityFrame frame in all)
            {
                Require(journal.Contains(frame.Commitment), "retained commitment was not found");
                Require(journal.ReadTail(frame.FrameOrdinal).Select(item => item.FrameOrdinal)
                    .SequenceEqual(all.Where(item => item.FrameOrdinal > frame.FrameOrdinal)
                        .Select(item => item.FrameOrdinal)), "tail disagreed with exclusive ordinal boundary");
            }
            JournalPrefixCommitment head = journal.Head.Commitment;
            Require(journal.ReadTail(head.FrameOrdinal).Count == 0, "head query returned a nonempty tail");
            Require(!journal.Contains(new JournalPrefixCommitment(new CanonicalEpochGeneration(2),
                head.FrameOrdinal, head.LastPublishedCommandSequence, head.PrefixDigest)),
                "same ordinal from another generation was accepted");
            Require(!journal.Contains(new JournalPrefixCommitment(head.CanonicalGeneration,
                head.FrameOrdinal, head.LastPublishedCommandSequence + 1, head.PrefixDigest)),
                "same ordinal with another sequence was accepted");
            Require(!journal.Contains(WithWrongDigest(head)), "tampered commitment was accepted");
            Require(!journal.Contains(WithWrongDigest(journal.Initial)), "tampered initial anchor was accepted");
            if (initial > 0)
                Require(!journal.Contains(new JournalPrefixCommitment(head.CanonicalGeneration,
                    initial - 1, 1, head.PrefixDigest)), "unretained older commitment was accepted");
            if (head.FrameOrdinal < long.MaxValue)
            {
                Throws<ArgumentOutOfRangeException>(() => journal.ReadTail(head.FrameOrdinal + 1));
                Require(!journal.Contains(new JournalPrefixCommitment(head.CanonicalGeneration,
                    head.FrameOrdinal + 1, 1, head.PrefixDigest)), "future commitment was accepted");
                Throws<HostAuthorityTerminalException>(() => journal.AppendStartAgainst(
                    new JournalPrefixCommitment(head.CanonicalGeneration, head.FrameOrdinal + 1, 1, head.PrefixDigest)));
                Throws<HostAuthorityTerminalException>(() => journal.AppendStartAgainst(WithWrongDigest(head)));
                Throws<HostAuthorityTerminalException>(() => journal.AppendStartAgainst(
                    new JournalPrefixCommitment(new CanonicalEpochGeneration(2), head.FrameOrdinal, 1, head.PrefixDigest)));
            }
            else
                Throws<HostAuthorityTerminalException>(() => journal.AppendTick());
            Require(journal.Head.Commitment.Equals(head), "failed operation changed journal head");
        }
        VerifyTailBoundaryIsolation();
        VerifyRestoreBoundaries();
    }

    internal static void VerifyTailBoundaryIsolation()
    {
        var journal = new Probe(91);
        journal.AppendTick();
        JournalPrefixCommitment anchorCommitment = journal.ReadTail(91)[0].Commitment;
        CommandPrefixAnchor anchor = Anchor(anchorCommitment);
        IReadOnlyList<AuthorityFrame> frames = journal.ReadTail(anchor.MarkerOrdinal);
        IReadOnlyList<ImmutablePayload> bytes = journal.Capture(anchor);
        Require(frames.Count == 1 && bytes.Count == 1
            && ReferenceEquals(bytes[0], frames[0].CanonicalBytes),
            "capture did not return the exact immutable bytes after its anchor");
        byte[] expected = bytes[0].ToArray();
        bytes[0].ToArray()[0] ^= 0xff;
        Require(bytes[0].ToArray().SequenceEqual(expected), "tail bytes exposed mutable storage");
        Throws<NotSupportedException>(() => ((IList<AuthorityFrame>)frames)[0] = frames[0]);
        Throws<NotSupportedException>(() => ((IList<ImmutablePayload>)bytes)[0] = bytes[0]);
        journal.AppendTick();
        Require(frames.Count == 1 && bytes.Count == 1,
            "previous query results changed when the journal appended frames");
        Require(journal.ReadTail(anchor.MarkerOrdinal).Count == 3
            && journal.Capture(anchor).Count == 3, "new tail omitted later frames");
        Require(journal.Capture(Anchor(journal.Head.Commitment)).Count == 0,
            "capture at the current head was not empty");
        Throws<InvalidOperationException>(() => journal.Capture(Anchor(WithWrongDigest(anchorCommitment))));
        Throws<InvalidOperationException>(() => journal.Capture(Anchor(new JournalPrefixCommitment(
            new CanonicalEpochGeneration(2), anchorCommitment.FrameOrdinal, 1, anchorCommitment.PrefixDigest))));
        Throws<ArgumentNullException>(() => journal.Capture(null!));
    }

    private static void VerifyRestoreBoundaries()
    {
        foreach (long initial in new[] { 109L, long.MaxValue - 1 })
        {
            var anchorPrefix = new JournalPrefixCommitment(new CanonicalEpochGeneration(1), initial, 1, Digest(3));
            CommandPrefixAnchor anchor = Anchor(anchorPrefix);
            var completion = new TickCompletionFrame(anchor.CanonicalGeneration, 1, 1,
                Digest(9), anchorPrefix, 1, 1);
            AuthorityFrame frame = Probe.Frame(anchorPrefix, AuthorityFrameKind.TickCompletion,
                new TickCompletionFrameCodec(1, 4096).Encode(completion));
            var restored = Probe.RestorePublished(anchor, completion, frame, frame.CanonicalBytes);
            Require(restored.Contains(anchorPrefix) && restored.Contains(frame.Commitment)
                && restored.ReadTail(initial).Count == 1 && restored.ReadTail(initial + 1).Count == 0,
                "restored anchor did not preserve direct-index origin");
            Require(restored.Capture(anchor)[0].Equals(frame.CanonicalBytes),
                "restored capture changed exact canonical bytes");
            byte[] tampered = frame.CanonicalBytes.ToArray();
            tampered[tampered.Length - 1] ^= 0x40;
            Throws<HostAuthorityTerminalException>(() => Probe.RestorePublished(
                anchor, completion, frame, new ImmutablePayload(tampered)));
            Throws<HostAuthorityTerminalException>(() => Probe.RestorePublished(
                Anchor(WithWrongDigest(anchorPrefix)), completion, frame, frame.CanonicalBytes));
        }
    }

    internal static CommandPrefixAnchor Anchor(JournalPrefixCommitment prefix)
        => new(prefix.CanonicalGeneration, 1, prefix.LastPublishedCommandSequence, prefix.FrameOrdinal, prefix);

    private static JournalPrefixCommitment WithWrongDigest(JournalPrefixCommitment prefix)
    {
        byte[] bytes = prefix.PrefixDigest.ToArray();
        bytes[0] ^= 0xff;
        return new JournalPrefixCommitment(prefix.CanonicalGeneration, prefix.FrameOrdinal,
            prefix.LastPublishedCommandSequence, new ImmutableDigest(bytes));
    }

    internal static ImmutableDigest Digest(byte value)
        => new(Enumerable.Repeat(value, 32).ToArray());

    internal sealed class Probe
    {
        private static readonly Type JournalType = typeof(JournalHead).Assembly.GetType(
            "ONI_Together.Multiplayer.Host.Journal.AuthoritativeCommandJournal", true)!;
        private static readonly Type SubmissionType = typeof(JournalHead).Assembly.GetType(
            "ONI_Together.Multiplayer.Host.Journal.AuthorityFrameSubmission", true)!;
        private readonly object _journal;
        private readonly MethodInfo _append;
        private readonly Func<JournalHead> _head;
        internal readonly Func<JournalPrefixCommitment, bool> Contains;
        internal readonly Func<long, IReadOnlyList<AuthorityFrame>> ReadTail;
        internal readonly Func<CommandPrefixAnchor, IReadOnlyList<ImmutablePayload>> Capture;
        internal JournalPrefixCommitment Initial { get; }
        internal JournalHead Head => _head();

        internal Probe(long initialOrdinal) : this(new JournalPrefixCommitment(
            new CanonicalEpochGeneration(1), initialOrdinal, 1, Digest(0))) { }

        private Probe(JournalPrefixCommitment prefix) : this(Create(prefix,
            Position(0, 1, Digest(0), prefix), 0L), prefix) { }

        private Probe(object journal, JournalPrefixCommitment initial)
        {
            _journal = journal;
            Initial = initial;
            _append = JournalType.GetMethod("Append", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _head = (Func<JournalHead>)JournalType.GetProperty("Head", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetMethod!.CreateDelegate(typeof(Func<JournalHead>), journal);
            Contains = Bind<Func<JournalPrefixCommitment, bool>>("ContainsCommitment");
            ReadTail = Bind<Func<long, IReadOnlyList<AuthorityFrame>>>("ReadTail");
            Capture = Bind<Func<CommandPrefixAnchor, IReadOnlyList<ImmutablePayload>>>("CaptureExactEnvelopeTail");
        }

        private T Bind<T>(string method) where T : Delegate
            => (T)JournalType.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate(typeof(T), _journal);

        internal void AppendTick()
        {
            JournalHead head = Head;
            if (head.FrameOrdinal == long.MaxValue)
            {
                // An already valid submission still must not be appendable
                // beyond the ordinal limit; use an old frame to reach the
                // journal's own overflow guard rather than overflowing here.
                AuthorityFrame retained = ReadTail(Initial.FrameOrdinal)[0];
                var old = new TickStartFrame(head.CanonicalGeneration, head.AuthoritativeTick + 1,
                    1, 1, 1, new CanonicalNativeStepPlan(1, 0.02f));
                Append(retained, old, "ForStart");
                return;
            }
            var start = new TickStartFrame(head.CanonicalGeneration, head.AuthoritativeTick + 1,
                1, 1, 1, new CanonicalNativeStepPlan(1, 0.02f));
            AuthorityFrame startFrame = Frame(head.Commitment, AuthorityFrameKind.TickStart,
                new TickStartFrameCodec(1, 4096).Encode(start));
            Append(startFrame, start, "ForStart");
            var completion = new TickCompletionFrame(head.CanonicalGeneration, start.Tick, 1,
                Digest(7), startFrame.Commitment, 1, 1);
            AuthorityFrame completeFrame = Frame(startFrame.Commitment, AuthorityFrameKind.TickCompletion,
                new TickCompletionFrameCodec(1, 4096).Encode(completion));
            Append(completeFrame, completion, "ForCompletion");
        }

        private void Append(AuthorityFrame frame, object body, string factory)
        {
            object submission = SubmissionType.GetMethod(factory, BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new[] { (object)frame, body })!;
            Invoke(_append, _journal, new[] { submission });
        }

        internal void AppendStartAgainst(JournalPrefixCommitment prior)
        {
            var start = new TickStartFrame(prior.CanonicalGeneration, Head.AuthoritativeTick + 1,
                1, 1, 1, new CanonicalNativeStepPlan(1, 0.02f));
            Append(Frame(prior, AuthorityFrameKind.TickStart,
                new TickStartFrameCodec(1, 4096).Encode(start)), start, "ForStart");
        }

        internal static AuthorityFrame Frame(JournalPrefixCommitment prior, AuthorityFrameKind kind, ImmutablePayload body)
        {
            var envelope = new CanonicalAuthorityEnvelope(ProtocolCompatibility.Current, 1,
                prior.CanonicalGeneration, checked(prior.FrameOrdinal + 1), kind, prior, 1, body);
            var codec = new AuthorityFrameEnvelopeCodec(1, 4096);
            return new AuthorityFrame(envelope, codec.Encode(envelope),
                JournalCommitmentCodec.Append(prior, envelope.Identity, body, 1));
        }

        internal static Probe RestorePublished(CommandPrefixAnchor anchor, TickCompletionFrame completion,
            AuthorityFrame frame, ImmutablePayload bytes)
        {
            var cut = new CanonicalCutIdentity("restored", anchor.CanonicalGeneration, 1, 1,
                anchor.MarkerOrdinal, ProtocolCompatibility.Current, "fixture");
            var registryBuilder = new SyncRegistryBuilder();
            new CanonicalControlRegistrationSource(new CanonicalControlExecutionSlot()).Register(registryBuilder);
            object journal = Create(frame.Commitment, Position(1, 1, completion.StateHash, completion.RequiredJournalCommitment),
                new HostSchedulerRestoreState(new HostSchedulerLinearization(1, 2, false),
                    new HostDeterminismVersions(1, 1), Array.Empty<ONIScheduledCommand>()),
                new HostCutCoordinatorRestoreState(
                    new HostCutCoordinatorStageRestoreState(CanonicalCutState.Published, new CoordinatorProgressRevision(1)),
                    new HostCutCoordinatorPlanRestoreState(cut, anchor),
                    new HostCutCoordinatorExecutionRestoreState(
                        new CanonicalControlExecutionIdentity(anchor.CanonicalGeneration, 1, 1, CommandKind.ControlCut), null!)),
                new CanonicalTailRestoreState(anchor, new[] { bytes }),
                new AuthorityFrameEnvelopeCodec(1, 4096), new CommandCodec(1, 4096),
                new TickStartFrameCodec(1, 4096), new TickCompletionFrameCodec(1, 4096), registryBuilder.Freeze());
            return new Probe(journal, anchor.PrefixCommitment);
        }

        private static HostAuthorityPosition Position(long tick, long sequence, ImmutableDigest hash,
            JournalPrefixCommitment required)
            => new(required.CanonicalGeneration, new HostAuthorityFrontier(tick, sequence),
                new AppliedSimulationReceipt(LogicalPeerId.HostSystem, required.CanonicalGeneration,
                    tick, sequence, hash, required));

        private static object Create(params object[] args)
        {
            try
            {
                return Activator.CreateInstance(JournalType, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, args, null)!;
            }
            catch (TargetInvocationException error) when (error.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }

        private static object? Invoke(MethodInfo method, object target, object[] args)
        {
            try { return method.Invoke(target, args); }
            catch (TargetInvocationException error) when (error.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }
    }

    private static void Throws<T>(System.Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
