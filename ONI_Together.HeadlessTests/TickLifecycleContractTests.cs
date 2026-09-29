using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class TickLifecycleContractTests
{
    internal static int RunCli()
    {
        try
        {
            SchedulerAndClientLifecycleOrderingIsFailClosed();
            Console.WriteLine("PASS  tick scheduler and client lifecycle contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL  tick scheduler and client lifecycle contract: " + error);
            return 1;
        }
    }

    internal static void SchedulerAndClientLifecycleOrderingIsFailClosed()
    {
        SchedulerRejectsDuplicateSequencesAcrossTicks();
        RestorePendingCommandsReenterTheSequenceGuard();
        CompletionReclaimsHostAndClientIndexes();
        HostTickPublicationAndCompletionRemainOrdered();
        ClientTickPendingAndCompletionRemainOrdered();
    }

    private static void SchedulerRejectsDuplicateSequencesAcrossTicks()
    {
        string source = Source("Multiplayer/Host/Simulation/TickAuthority.cs");
        string scheduler = Type(source, "HostTickScheduler");
        string schedule = Method(scheduler, "Schedule");
        string fresh = Constructor(scheduler, "schedulerVersion");

        Require(scheduler, "private long _scheduledSequenceFrontier;");
        RequireOrdered(fresh,
            "_lastExecutedSequence = position.LastExecutedSequence;",
            "_scheduledSequenceFrontier = _lastExecutedSequence;");
        RequireOrdered(schedule,
            "command.Sequence <= _scheduledSequenceFrontier",
            "Fail(",
            "_scheduledSequenceFrontier = command.Sequence;",
            "_buckets.TryGetValue");
    }

    private static void RestorePendingCommandsReenterTheSequenceGuard()
    {
        string source = Source("Multiplayer/Host/Simulation/TickAuthority.cs");
        string scheduler = Type(source, "HostTickScheduler");
        string restore = Constructor(scheduler, "restore");
        string schedule = Method(scheduler, "Schedule");

        RequireOrdered(restore,
            "_lastExecutedSequence = position.LastExecutedSequence;",
            "_scheduledSequenceFrontier = _lastExecutedSequence;",
            "foreach (ONIScheduledCommand command in restore.PendingCommands)",
            "Schedule(command);");
        Require(schedule, "command.Sequence <= _scheduledSequenceFrontier");
        RequireAbsent(restore, "_buckets.Add(command.Tick");
    }

    private static void CompletionReclaimsHostAndClientIndexes()
    {
        string authority = Source("Multiplayer/Host/Simulation/TickAuthority.cs");
        string scheduler = Type(authority, "HostTickScheduler");
        string completion = Method(scheduler, "CommitCompletion");
        string ledgerSource = Source("Multiplayer/Client/Syncing/ClientPendingTickLedger.cs");
        string ledger = Type(ledgerSource, "ClientPendingTickLedger");
        string commitMatch = Method(ledger, "CommitMatch");

        RequireOrdered(completion,
            "_currentTick = frozen.Execution.Tick;",
            "_lastExecutedSequence = frozen.DerivedLastExecutedSequence;",
            "_buckets.Remove(_currentTick);");
        RequireAbsent(completion,
            "_scheduledSequenceFrontier = _lastExecutedSequence;");
        Require(commitMatch,
            "public ClientStepResult CommitMatch(ClientMatchedTick matched)");
        RequireOrdered(commitMatch,
            "if (_terminal != null)",
            "return _terminal;",
            "if (_localStateHash == null",
            "return Fail(",
            "ClientFailureCode.TickCompletionMismatch,",
            "_starts.Remove(tick);",
            "_completions.Remove(tick);",
            "_localStateHash = null;",
            "return ClientStepResult.Of(ClientStepStatus.Applied);");
        RequireAbsent(commitMatch, "throw new InvalidOperationException");
        RequireOrdered(ledger,
            "private ClientStepResult Fail(ClientFailureCode code, string detail)",
            "_terminal = ClientStepResult.Terminal(code, detail);",
            "return _terminal;");
        RequireOrdered(commitMatch,
            "_starts.Remove(tick);",
            "_completions.Remove(tick);",
            "_localStateHash = null;");
    }

    private static void HostTickPublicationAndCompletionRemainOrdered()
    {
        string source = Source("Multiplayer/Host/HostAuthorityTickLifecycle.cs");
        string lifecycle = Type(source, "HostAuthorityCoordinator");
        string begin = Method(lifecycle, "BeginTick");
        string complete = Method(lifecycle, "CompleteTick");

        RequireOrdered(begin,
            "_scheduler.PreviewNext(nativeStepPlan);",
            "_cut.AuthorizeTickStart(frozen.Execution);",
            "PublishTickStart(frozen, out startFrame);",
            "_activeTick = frozen;",
            "DispatchOutsideGate(new[] { handoff });",
            "_ports.Simulation.Simulator.ExecuteCommands(frozen.Execution);");
        RequireOrdered(complete,
            // No trailing semicolon: the hash is now one branch of the sealing
            // cadence's ternary. What this pins is the order -- the hash is
            // computed before the completion is published, whichever branch
            // produced it.
            ".ComputeStateHash(",
            "frozen.Execution,",
            // The phase is part of the seal's key, and the ordinary tick seal
            // is the post-execution one. A caller that omitted it would produce
            // a seal that collides with the pre-CUT seal of the same tick.
            "StateHashSealPhase\n                                    .PostExecution)",
            "PublishTickCompletion(frozen, stateHash, out handoff);",
            "_cut.OnTickCompleted(frozen.Execution, outcome.HostAppliedReceipt);",
            "_activeTick = null;",
            "DispatchOutsideGate(new[] { handoff });");
    }

    private static void ClientTickPendingAndCompletionRemainOrdered()
    {
        string ledgerSource = Source("Multiplayer/Client/Syncing/ClientPendingTickLedger.cs");
        string ledger = Type(ledgerSource, "ClientPendingTickLedger");
        string admitStart = Method(ledger, "AdmitStart");
        string admitCompletion = Method(ledger, "AdmitCompletion");
        string engineSource = Source("Multiplayer/Client/Syncing/ClientSimulatorEngine.cs");
        string engine = Type(engineSource, "ClientSimulatorEngine");
        string admitControl = Method(engine, "AdmitControl");
        string completeTick = Method(engine, "CompleteTick");
        string applyMatch = Method(engine, "ApplyMatch");
        string coordinatorSource = Source(
            "Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string coordinator = Type(coordinatorSource, "ClientAppliedCheckpointCoordinator");
        string coordinateApply = Method(coordinator, "ApplyMatchedTick");

        RequireOrdered(admitStart,
            "start.Tick != expectedTick",
            "_starts.ContainsKey(start.Tick)",
            "_starts.Count >= _capacity",
            "_starts.Add(start.Tick");
        RequireOrdered(admitCompletion,
            "tick != expectedTick || !_starts.ContainsKey(tick)",
            "_completions.ContainsKey(tick)",
            "_completions.Add(tick, control);");
        RequireOrdered(admitControl,
            "_pendingTicks.PreviewArm(",
            "FreezeCommands(",
            "_pendingTicks.Admit(");
        // The native plan slot holds one plan. Admission used to fill it, which
        // is fine while the client executes each tick before the next start
        // arrives and wrong for a joiner replaying a journal backlog: it admits
        // many starts before executing any, and the second arm threw. The slot
        // is filled one tick at a time by the simulation loop instead.
        RequireAbsent(admitControl, "_nativeStepPlans.Arm(");
        RequireOrdered(Method(engine, "ArmNextPendingTick"),
            "_pendingTicks.TryPeekNextStart(",
            "_nativeStepPlans.TryArmIdle(");
        RequireOrdered(completeTick,
            "ComputeStateHash(lease);",
            "_pendingTicks.RecordLocalCompletion(",
            "ApplyMatch(matched);");
        Require(applyMatch, "_checkpointCoordinator.ApplyMatchedTick(matched);");
        RequireOrdered(coordinateApply,
            "_applyCursor.PrepareCandidate(",
            "_journal.CaptureAfter(",
            "_store.Commit(_checkpoint.Revision, checkpoint)",
            "_applyCursor.CommitCandidate(candidate)",
            "ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched);",
            "if (committedMatch.IsFailure)",
            "return committedMatch;",
            "_commands.RemoveCompleted(");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("tick lifecycle source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string Method(string type, string methodName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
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
            throw new InvalidOperationException("tick lifecycle contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("tick lifecycle contract forbids: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "tick lifecycle contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
