using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class JournalContractTests
{
    internal static int RunCli()
    {
        try
        {
            JournalPreviewRestoreAndPublicationAreFailClosed();
            Console.WriteLine("PASS  journal ordering and cut-tail contract");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                "FAIL  journal ordering and cut-tail contract: " + exception);
            return 1;
        }
    }
    internal static void JournalPreviewRestoreAndPublicationAreFailClosed()
    {
        CommandSequencerSeparatesPreviewFromExactCommit();
        AuthorityFramePreviewExtendsTheSuppliedVirtualHead();
        JournalAppendMutatesOnlyAfterValidation();
        RestoreReplaysExactTailBeforeValidatingCutState();
        CutRestoreValidationRequiresExactCanonicalFrontiers();
        CutAnchorAndRetainedTailShareOneExclusiveBoundary();
        SeedCoverageContinuesAfterAnchorAndAllowsAnEmptyTail();
        ProposalPreparationBuildsOneVirtualJournalChain();
        CommandPublicationCommitsJournalBeforeDependentFrontiers();
        PublicationFailuresAbortOrPoisonAtTheIrreversibleBoundary();
    }
    private static void CommandSequencerSeparatesPreviewFromExactCommit()
    {
        string source = Source("Multiplayer/Host/Admission/CommandSequencer.cs");
        string sequencer = Type(source, "CommandSequencer");
        string preview = Method(sequencer, "Preview");
        string commit = Method(sequencer, "Commit");
        RequireOrdered(preview,
            "earliestTick < 0 || offset < 0",
            "_lastSequence > long.MaxValue - offset - 1L",
            "HostAuthorityFailureCode.SequenceConflict",
            "Math.Max(earliestTick, _lastScheduledTick)",
            "_lastSequence + offset + 1L");
        RequireAbsent(preview, "_lastSequence =");
        RequireAbsent(preview, "_lastScheduledTick =");
        RequireOrdered(commit,
            "allocation == null",
            "allocation.CanonicalGeneration != _generation",
            "allocation.Sequence != _lastSequence + 1",
            "allocation.Tick < _lastScheduledTick",
            "HostAuthorityFailureCode.SequenceConflict",
            "_lastSequence = allocation.Sequence;",
            "_lastScheduledTick = allocation.Tick;");
    }
    private static void AuthorityFramePreviewExtendsTheSuppliedVirtualHead()
    {
        string source = Source("Multiplayer/Host/Journal/AuthorityFrameFactory.cs");
        string factory = Type(source, "AuthorityFrameFactory");
        string constructor = Constructor(factory, "registry");
        string createCommand = Method(factory, "CreateCommand");
        string preview = Method(factory, "PreviewCommand");
        string createStart = Method(factory, "CreateTickStart");
        string createCompletion = Method(factory, "CreateTickCompletion");
        string requireExactBody = Method(factory, "RequireExactBody");
        string create = Method(factory, "Create", parameterCount: 3);
        Require(factory, "private readonly CommandCodec _commandCodec;");
        Require(factory, "private readonly TickStartFrameCodec _tickStartCodec;");
        Require(factory, "private readonly TickCompletionFrameCodec _tickCompletionCodec;");
        Require(factory, "private readonly SyncRegistry _registry;");
        RequireOrdered(constructor,
            "AuthoritativeCommandJournal journal",
            "AuthorityFrameEnvelopeCodec envelopeCodec",
            "CommandCodec commandCodec",
            "TickStartFrameCodec tickStartCodec",
            "TickCompletionFrameCodec tickCompletionCodec",
            "SyncRegistry registry",
            "_commandCodec = commandCodec ??",
            "_tickStartCodec = tickStartCodec ??",
            "_tickCompletionCodec = tickCompletionCodec",
            "_registry = registry ??");
        RequireOrdered(createCommand,
            "JournalHead head = _journal.Head;",
            "RequireCommandFrontier(command, head);",
            "RequireExactBody(",
            "_commandCodec.Encode(command, _registry), canonical",
            "Create(AuthorityFrameKind.Command, canonical, head)");
        RequireOrdered(preview,
            "RequireCommandFrontier(command, head);",
            "RequireExactBody(",
            "_commandCodec.Encode(command, _registry), canonical",
            "Create(AuthorityFrameKind.Command, canonical, head)");
        RequireAbsent(preview, "_journal.Head");
        RequireOrdered(createStart,
            "tickStart == null",
            "JournalHead head = _journal.Head;",
            "RequireGeneration(tickStart.CanonicalGeneration, head);",
            "RequireExactBody(_tickStartCodec.Encode(tickStart), canonical);",
            "Create(AuthorityFrameKind.TickStart, canonical, head)");
        RequireOrdered(createCompletion,
            "completion == null",
            "JournalHead head = _journal.Head;",
            "RequireGeneration(completion.CanonicalGeneration, head);",
            "RequireExactBody(",
            "_tickCompletionCodec.Encode(completion), canonical",
            "Create(AuthorityFrameKind.TickCompletion, canonical, head)");
        RequireOrdered(requireExactBody,
            "supplied == null || !expected.Equals(supplied)",
            "HostAuthorityFailureCode.FrameConflict");
        RequireOrdered(create,
            "head == null",
            "canonicalBytes == null || canonicalBytes.Length == 0",
            "head.FrameOrdinal == long.MaxValue",
            "long ordinal = head.FrameOrdinal + 1;",
            "kind == AuthorityFrameKind.Command",
            "NextCommandSequence(head)",
            "head.LastCommandSequence",
            "head.CanonicalGeneration",
            "head.Commitment",
            "lastPublishedCommandSequence",
            "_envelopeCodec.Encode(envelope)",
            "JournalCommitmentCodec.Append(",
            "head.Commitment",
            "envelope.Identity",
            "envelope.Body",
            "lastPublishedCommandSequence",
            "new AuthorityFrame(");
    }
    private static void JournalAppendMutatesOnlyAfterValidation()
    {
        string source = Source("Multiplayer/Host/Journal/AuthoritativeCommandJournal.cs");
        string journal = Type(source, "AuthoritativeCommandJournal");
        string append = Method(journal, "Append");
        string appendCommand = Method(journal, "AppendCommand");
        string appendStart = Method(journal, "AppendTickStart");
        string appendCompletion = Method(journal, "AppendTickCompletion");

        RequireOrdered(append,
            "ValidateFrame(submission);",
            "AppendCommand(submission.Command)",
            "AppendTickStart(submission.TickStart)",
            "AppendTickCompletion(submission.TickCompletion)",
            "_frames.Add(submission.Frame);",
            "_head = new JournalHead(submission.Frame.Commitment");
        RequireOrdered(appendCommand,
            "command.Sequence != _head.LastCommandSequence + 1",
            "command.Tick < _lastScheduledTick",
            "command.Tick < EarliestJournalAdmissionTick()",
            "command.CanonicalGeneration != _head.CanonicalGeneration",
            "Fail(",
            "_pendingCommands.Add(command);",
            "_lastScheduledTick = command.Tick;");
        RequireOrdered(appendStart,
            "PendingFrontierFor(start.Tick)",
            "_openTick.HasValue",
            "start.Tick != _head.AuthoritativeTick + 1",
            "start.ExecutableThroughSequence != expectedFrontier",
            "start.ExecutableThroughSequence > _head.LastCommandSequence",
            "_openTick = start.Tick;");
        RequireOrdered(appendCompletion,
            "completion.Tick != _openTick.Value",
            "completion.LastExecutedSequence",
            "!= _openTickExecutableThroughSequence.Value",
            "completion.RequiredJournalCommitment.Equals(_head.Commitment)",
            "_lastExecutedSequence = completion.LastExecutedSequence;",
            "_pendingCommands.RemoveAll",
            "_openTick = null;",
            "_lastCompletion = completion;");
    }
    private static void RestoreReplaysExactTailBeforeValidatingCutState()
    {
        string source = Source("Multiplayer/Host/Journal/AuthoritativeCommandJournal.cs");
        string journal = Type(source, "AuthoritativeCommandJournal");
        string restore = Constructor(journal, "postCutTail");
        string restoreSubmission = Method(journal, "RestoreSubmission");
        string validateHead = Method(journal, "ValidateRestoredHead");
        string prepareFirst = Method(journal, "PrepareFirstRestoredFrame");
        RequireOrdered(restore,
            "InitializeFromTailAnchor(postCutTail.Anchor);",
            "foreach (ImmutablePayload bytes in postCutTail.ExactEnvelopeBytes)",
            "RestoreSubmission(",
            "ValidateRestoredVersions(submission, scheduler);",
            "PrepareFirstRestoredFrame(submission);",
            "Append(submission);",
            "restoredTail.Add(submission);",
            "restoredPending.Add(submission.Command);",
            "ValidateRestoredHead(",
            "ValidateRestoredCutState(restoredTail, scheduler, cut, position);");
        RequireOrdered(restoreSubmission,
            "envelopeCodec.TryDecode(",
            "!envelope.PriorJournalCommitment.Equals(_head.Commitment)",
            "JournalCommitmentCodec.Append(",
            "RestoreTypedSubmission(");
        RequireOrdered(validateHead,
            "long schedulerSequenceFrontier = scheduler.PendingCommands.Count == 0",
            "position.LastExecutedSequence",
            "scheduler.PendingCommands[scheduler.PendingCommands.Count - 1].Sequence",
            "!_head.Commitment.Equals(prefix)",
            "_head.AuthoritativeTick != position.CurrentTick",
            "_lastExecutedSequence != position.LastExecutedSequence",
            "_lastScheduledTick != scheduler.LastScheduledTick",
            "_head.LastCommandSequence != schedulerSequenceFrontier",
            "_openTick.HasValue",
            "CompletionMatchesReceipt(",
            "ValidateRestoredPending(");
        RequireOrdered(prepareFirst,
            "_tailAnchor == null || _frames.Count != 0",
            "submission.TickCompletion == null",
            "completion.CanonicalGeneration != _tailAnchor.CanonicalGeneration",
            "completion.Tick != _tailAnchor.CutTick",
            "completion.LastExecutedSequence != _tailAnchor.CutSequence",
            "completion.RequiredJournalCommitment.Equals(",
            "_tailAnchor.PrefixCommitment",
            "Fail(",
            "_openTick = completion.Tick;",
            "_openTickExecutableThroughSequence = completion.LastExecutedSequence;");
    }
    private static void CutRestoreValidationRequiresExactCanonicalFrontiers()
    {
        string source = Source(
            "Multiplayer/Host/Journal/AuthoritativeCommandJournal.RestoreValidation.cs");
        string journal = Type(source, "AuthoritativeCommandJournal");
        string dispatch = Method(journal, "ValidateRestoredCutState");
        string published = Method(journal, "ValidatePublishedCutState");
        string scheduled = Method(journal, "ValidateRestoreScheduledState");
        string live = Method(journal, "ValidateLiveCutState");
        string completionIndex = Method(journal, "CutCompletionIndex");
        string transition = Method(journal, "MatchesCutTransition");
        string anchoredCompletion = Method(journal, "MatchesAnchoredCutCompletion");
        RequireOrdered(dispatch,
            "!cut.Plan.IsPresent",
            "case CanonicalCutState.Published:",
            "ValidatePublishedCutState",
            "case CanonicalCutState.RestoreScheduled:",
            "ValidateRestoreScheduledState",
            "case CanonicalCutState.Live:",
            "ValidateLiveCutState",
            "default:",
            "Fail(");
        RequireOrdered(published,
            "CutCompletionIndex(tail, cut.Plan.PrefixAnchor)",
            "completionIndex < 0 || tail.Count != completionIndex + 1",
            "scheduler.PendingCommands.Count != 0",
            "scheduler.AdmissionFloor != checked(identity.CutTick + 1)",
            "position.CurrentTick != identity.CutTick",
            "position.LastExecutedSequence != identity.CutSequence",
            "MatchesCutTransition(",
            "tail, completionIndex, identity, cut.Plan.PrefixAnchor",
            "CompletionMatchesReceipt(",
            "tail[completionIndex].TickCompletion");
        RequireOrdered(scheduled,
            "CutCompletionIndex(tail, cut.Plan.PrefixAnchor)",
            "int restoreIndex = completionIndex + 1;",
            "completionIndex < 0 || tail.Count != restoreIndex + 1",
            "scheduler.PendingCommands.Count != 1",
            "scheduler.AdmissionFloor != checked(identity.CutTick + 2)",
            "MatchesCutTransition(",
            "tail[completionIndex].TickCompletion",
            "MatchesRestoreCommand(tail[restoreIndex].Command, cut)",
            "MatchesRestoreCommand(scheduler.PendingCommands[0], cut)");
        RequireOrdered(live,
            "CutCompletionIndex(tail, cut.Plan.PrefixAnchor)",
            "int restoreIndex = completionIndex + 1;",
            "int restoreStartIndex = restoreIndex + 1;",
            "int restoreCompletionIndex = restoreStartIndex + 1;",
            "completionIndex < 0 || tail.Count < restoreCompletionIndex + 1",
            "scheduler.AdmissionFloor != checked(identity.CutTick + 2)",
            "MatchesCutTransition(",
            "MatchesRestoreCommand(tail[restoreIndex].Command, cut)",
            "MatchesRestoreStart(",
            "tail[restoreStartIndex]",
            "MatchesRestoreCompletion(");
        RequireOrdered(completionIndex,
            "tail.Count == 0",
            "MatchesAnchoredCutCompletion(tail[0], anchor) ? 0 : 1");
        RequireOrdered(transition,
            "completionIndex == 0",
            "MatchesAnchoredCutCompletion(tail[0], anchor)",
            "tail.Count > 1",
            "MatchesCutStart(tail[0], cut)",
            "MatchesCutCompletion(tail[1], tail[0], cut)");
        RequireOrdered(anchoredCompletion,
            "submission.TickCompletion.CanonicalGeneration",
            "== anchor.CanonicalGeneration",
            "submission.TickCompletion.Tick == anchor.CutTick",
            "submission.TickCompletion.LastExecutedSequence",
            "== anchor.CutSequence",
            "submission.TickCompletion.RequiredJournalCommitment.Equals(",
            "anchor.PrefixCommitment",
            "submission.Frame.Commitment.LastPublishedCommandSequence",
            "== anchor.CutSequence");
    }
    private static void CutAnchorAndRetainedTailShareOneExclusiveBoundary()
    {
        string anchorSource = Source(
            "Multiplayer/Common/Persistence/CanonicalSnapshot.cs");
        string anchor = Type(anchorSource, "CommandPrefixAnchor");
        string anchorConstructor = Constructor(anchor, "prefixCommitment");
        string journalSource = Source(
            "Multiplayer/Host/Journal/AuthoritativeCommandJournal.cs");
        string journal = Type(journalSource, "AuthoritativeCommandJournal");
        string capture = Method(journal, "CaptureExactEnvelopeTail");
        string genesisSource = Source(
            "Multiplayer/Host/Simulation/FreshGenesisTickTransaction.cs");
        string genesis = Type(genesisSource, "FreshGenesisTickTransaction");
        string restore = Method(genesis, "CreateRestore");
        RequireOrdered(anchorConstructor,
            "prefixCommitment.CanonicalGeneration != canonicalGeneration",
            "prefixCommitment.FrameOrdinal != markerOrdinal",
            "prefixCommitment.LastPublishedCommandSequence != cutSequence",
            "PrefixCommitment = prefixCommitment;");
        RequireOrdered(capture,
            "ContainsCommitment(anchor.PrefixCommitment)",
            "foreach (AuthorityFrame frame in _frames)",
            "frame.FrameOrdinal > anchor.MarkerOrdinal",
            "tail.Add(new ImmutablePayload(frame.CanonicalBytes.ToArray()))");
        RequireOrdered(restore,
            "new CommandPrefixAnchor(",
            "frames.TickStartEnvelope.Commitment",
            "new CanonicalTailRestoreState(",
            "anchor",
            "frames.TickCompletionEnvelope.CanonicalBytes");
        RequireAbsent(restore,
            "frames.TickStartEnvelope.CanonicalBytes");
    }
    private static void SeedCoverageContinuesAfterAnchorAndAllowsAnEmptyTail()
    {
        string source = Source("Multiplayer/Host/HostAuthoritySeed.cs");
        string seed = Type(source, "HostAuthoritySeed");
        string covers = Method(seed, "CausallyCovers", parameterCount: 3);
        RequireOrdered(covers,
            "tail.Anchor.CanonicalGeneration != head.CanonicalGeneration",
            "candidate.CanonicalGeneration != head.CanonicalGeneration",
            "JournalPrefixCommitment current = tail.Anchor.PrefixCommitment;",
            "bool found = current.Equals(candidate);",
            "for (int index = 0; index < tail.ExactEnvelopeBytes.Count; index++)",
            "TryDecodeEnvelope(",
            "!envelope.PriorJournalCommitment.Equals(current)",
            "current = JournalCommitmentCodec.Append(",
            "found |= current.Equals(candidate);",
            "return found && current.Equals(head);");
        RequireAbsent(covers, "tail.ExactEnvelopeBytes.Count == 0");
        RequireAbsent(covers, "anchorEnvelope");
    }
    private static void ProposalPreparationBuildsOneVirtualJournalChain()
    {
        string source = Source("Multiplayer/Host/HostAuthorityCommandCommit.cs");
        string coordinator = Type(source, "HostAuthorityCoordinator");
        string commit = Method(coordinator, "CommitProposalLocked");
        string prepare = Method(coordinator, "PrepareCommandFrames");
        RequireOrdered(commit,
            "new AuthorityPlanReservationTransaction()",
            "new List<SequenceAllocation>()",
            "new List<ONIScheduledCommand>()",
            "new List<AuthorityFrameSubmission>()",
            "_admission.TryPrepare(",
            "PrepareCommandFrames(prepared, allocations, commands, submissions);",
            "publicationStarted = true;",
            "PublishCommandPlan(");
        RequireOrdered(prepare,
            "JournalHead virtualHead = _journal.Head;",
            "_sequencer.Preview(_scheduler.EarliestAdmissionTick, index)",
            "CreateCommand(",
            "_frames.PreviewCommand(command,",
            "virtualHead)",
            "virtualHead = new JournalHead(submission.Frame.Commitment",
            "allocations.Add(allocation);",
            "commands.Add(command);",
            "submissions.Add(submission);");
        RequireAbsent(prepare, "_journal.Append(");
        RequireAbsent(prepare, "_sequencer.Commit(");
        RequireAbsent(prepare, "_scheduler.Schedule(");
    }
    private static void CommandPublicationCommitsJournalBeforeDependentFrontiers()
    {
        string source = Source("Multiplayer/Host/HostAuthorityCommandCommit.cs");
        string coordinator = Type(source, "HostAuthorityCoordinator");
        string publish = Method(coordinator, "PublishCommandPlan");
        RequireOrdered(publish,
            "ReservePlanOutboxes(submissions)",
            "bool published = false;",
            "_journal.Append(submissions[index]);",
            "published = true;",
            "_sequencer.Commit(allocations[index]);",
            "_scheduler.Schedule(commands[index]);",
            "planReservations.CommitAfterJournalAppend();",
            // The tail cursor is written after the append that publishes the
            // frame and before that frame's outbox commits responsibility --
            // rwmt 05: "commit plan reservations, record TailAcceptedCursor and
            // commit outboxes". Recording it before the append would claim a
            // delivery for a frame that may never be published.
            "_leases.RecordTailAccepted(",
            "reservations[index].Request.FrozenRemoteLiveLeases,",
            "submissions[index].Frame);",
            "handoffs.Add(",
            "_egress.CommitResponsibilityUnderGate(reservations[index])");
    }
    private static void PublicationFailuresAbortOrPoisonAtTheIrreversibleBoundary()
    {
        string source = Source("Multiplayer/Host/HostAuthorityCommandCommit.cs");
        string coordinator = Type(source, "HostAuthorityCoordinator");
        string commit = Method(coordinator, "CommitProposalLocked");
        string publish = Method(coordinator, "PublishCommandPlan");
        string reserve = Method(coordinator, "ReservePlanOutboxes");
        RequireOrdered(commit,
            "bool publicationStarted = false;",
            "PrepareCommandFrames(",
            "publicationStarted = true;",
            "PublishCommandPlan(",
            "catch",
            "if (!publicationStarted) planReservations.AbortBeforePublication();");
        RequireOrdered(commit,
            "_causal.Add(",
            "catch (Exception exception)",
            "MarkTerminal();",
            "HostAuthorityFailureCode.CausalConflict");
        RequireOrdered(publish,
            "catch (Exception exception)",
            "if (published)",
            "planReservations.PoisonAfterPublicationFailure();",
            "MarkTerminal();",
            "if (exception is HostAuthorityTerminalException) throw;",
            "HostAuthorityFailureCode.InvalidStateTransition",
            "planReservations.AbortBeforePublication();",
            "finally",
            "reservation.Dispose()");
        RequireOrdered(reserve,
            "_leases.FreezeLiveEgress();",
            "_egress.Reserve(",
            "catch",
            "reservation.Dispose();",
            "throw;");
    }
    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("journal source is missing: " + path);
        return File.ReadAllText(path);
    }
    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }
    private static string Method(string type, string methodName, int? parameterCount = null)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName
                && (!parameterCount.HasValue
                    || node.ParameterList.Parameters.Count == parameterCount.Value))
            .ToFullString();
    }
    private static string Constructor(string type, string parameterName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Identifier.ValueText == parameterName)).ToFullString();
    }
    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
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
        throw new DirectoryNotFoundException("Could not locate ONI_Together repository root.");
    }
    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("journal contract is missing: " + token);
    }
    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("journal contract forbids: " + token);
    }
    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "journal contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
