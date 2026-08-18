namespace ONI_Together.HeadlessTests;

internal static class ClientScheduledCommandFrontierContractTests
{
    internal static int RunCli()
    {
        try
        {
            BufferBindsAppliedFrontierAndRejectsStaleCommands();
            BufferUsesExactReceiptRemoval();
            ReceiveCursorDoesNotAdvanceBeforeBufferAcceptance();
            ClientAndHostCreateTheSameCommandRandomScope();
            Console.WriteLine("PASS client scheduled command frontier contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client scheduled command frontier contract: " + error);
            return 1;
        }
    }

    private static void BufferBindsAppliedFrontierAndRejectsStaleCommands()
    {
        string source = Source(
            "Multiplayer/Client/Syncing/ScheduledCommandBuffer.cs");
        Require(source, "AppliedSimulationReceipt initialAppliedReceipt");
        Require(source, "private AppliedSimulationReceipt _appliedReceipt;");
        RequireOrdered(source,
            "command.Sequence <= _appliedReceipt.LastExecutedSequence",
            "command.Tick <= _appliedReceipt.CompletedTick",
            "_bySequence.TryGetValue",
            "_commands.Add(key, item)");
        Require(source, "ClientFailureCode.TickRegression");
        Require(source, "ClientFailureCode.ConflictingDuplicate");
        Require(source, "ClientFailureCode.BufferCapacityExceeded");
    }

    private static void BufferUsesExactReceiptRemoval()
    {
        string source = Source(
            "Multiplayer/Client/Syncing/ScheduledCommandBuffer.cs");
        Require(source,
            "public ClientStepResult RemoveCompleted(AppliedSimulationReceipt receipt)");
        RequireOrdered(source,
            "receipt.CanonicalGeneration != _generation",
            "receipt.CompletedTick != _appliedReceipt.CompletedTick + 1",
            "key.Tick == receipt.CompletedTick",
            "_appliedReceipt = receipt");
        string ledger = Source(
            "Multiplayer/Client/Syncing/ClientPendingTickLedger.cs");
        Require(ledger,
            "public ClientStepResult CommitMatch(ClientMatchedTick matched)");
        RequireOrdered(ledger,
            "if (_terminal != null)",
            "return _terminal;",
            "if (_localStateHash == null",
            "return Fail(",
            "_starts.Remove(tick);",
            "_completions.Remove(tick);",
            "_localStateHash = null;",
            "return ClientStepResult.Of(ClientStepStatus.Applied);");
        string coordinator = Source(
            "Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        RequireOrdered(coordinator,
            "_applyCursor.CommitCandidate(candidate)",
            "ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched)",
            "if (committedMatch.IsFailure)",
            "return committedMatch;",
            "_commands.RemoveCompleted(",
            "committed.Checkpoint.AppliedReceipt");
    }

    private static void ReceiveCursorDoesNotAdvanceBeforeBufferAcceptance()
    {
        string source = Source(
            "Multiplayer/Client/Syncing/JournalReceiveCursor.cs");
        RequireOrdered(source,
            "ClientStepResult buffered = Buffer(item)",
            "if (buffered.IsFailure)",
            "_accepted.Add(item.Frame.FrameOrdinal, item)",
            "_commitment = expected");
        Require(source, "CaptureFramesAfter");
        Require(source, "internal ClientStepResult CommitApplied(JournalPrefixCommitment appliedCommitment)");
        // The cursor must not retain applied frames: everything it holds sits
        // in (_appliedFloor, _commitment], and CommitApplied both trims the
        // window and advances the floor. A whole-session lineage dictionary
        // was an unbounded leak scanned by every Boehm collection.
        RequireAbsent(source, "_lineage");
        RequireOrdered(source,
            "if (item.Frame.FrameOrdinal <= _appliedFloor.FrameOrdinal)",
            "return ClientStepResult.Of(ClientStepStatus.Duplicate);",
            "if (_accepted.TryGetValue(item.Frame.FrameOrdinal, out ReceivedAuthorityFrame accepted))",
            "return CheckDuplicate(accepted, item);");
        RequireOrdered(source,
            "foreach (long ordinal in completed)",
            "_accepted.Remove(ordinal);",
            "if (appliedCommitment.FrameOrdinal > _appliedFloor.FrameOrdinal)",
            "_appliedFloor = appliedCommitment;");
        RequireAbsent(source, "_executor.Execute");
    }

    private static void ClientAndHostCreateTheSameCommandRandomScope()
    {
        string contracts = Source("Multiplayer/Common/Syncing/SyncContracts.cs");
        Require(contracts, "public interface ICommandRandomScope");
        Require(contracts, "RandomStreamId StreamId { get; }");
        Require(contracts, "ulong NextUInt64();");

        string context = Source(
            "Multiplayer/Common/Syncing/CommandExecutionContext.cs");
        Require(context, "public ICommandRandomScope Random { get; }");
        Require(context, "public RandomStreamId RandomStreamId => Random.StreamId;");

        string bridge = Source(
            "Multiplayer/GameBridge/Simulation/RandomStateBridge.cs");
        Require(bridge,
            "public interface IDeterministicRandomStream : ICommandRandomScope");

        string client = Source(
            "Multiplayer/Client/Syncing/ClientCommandExecutor.cs");
        RequireOrdered(client,
            "ISessionRandomStatePort _randomState",
            "if (!_randomState.IsBound)",
            "registration.DecodePayload(",
            "registration.ResolveTarget(",
            "RandomStreamId.Command(",
            "_randomState.Create(streamId)",
            "registration.Execute(",
            "new CommandExecutionContext(");

        string host = Source(
            "Multiplayer/Integration/Bootstrap/TypedHostSimulatorPort.cs");
        RequireOrdered(host,
            "RandomStreamId.Command(",
            "ICommandRandomScope random = _dependencies.RandomState.Create(streamId)",
            "new CommandExecutionContext(",
            "command, random, CommandExecutionMode.Live");

        string factory = Source("Multiplayer/Client/ClientSessionFactory.cs");
        Require(factory, "public ISessionRandomStatePort CommandRandomState { get; }");
        Require(factory, "new ClientCommandExecutor(\n                    _catalogs.Execution,\n                    _ports.CommandRandomState)");
    }

    private static string Source(string relativePath)
    {
        string root = FindRepositoryRoot();
        return File.ReadAllText(Path.Combine(root, "ONI_Together", relativePath));
    }

    private static string FindRepositoryRoot()
    {
        string? current = AppContext.BaseDirectory;
        while (current != null)
        {
            if (File.Exists(Path.Combine(current, "ONI_Together.sln")))
                return current;
            current = Directory.GetParent(current)?.FullName;
        }
        throw new InvalidOperationException("Repository root was not found.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Missing source token: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected source token: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int index = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "Missing or unordered source token: " + token);
            previous = index;
        }
    }
}
