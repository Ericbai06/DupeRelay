using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientSnapshotTailContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientSnapshotTailIsFailClosed();
            Console.WriteLine("PASS client snapshot/tail pipeline contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client snapshot/tail pipeline contract: " + error);
            return 1;
        }
    }

    internal static void ClientSnapshotTailIsFailClosed()
    {
        SnapshotCoordinatorRequiresIdentityAndObservation();
        EpochAdmissionAndTransitionsRemainBound();
        WorldLoadFenceIsOneShotAndCapabilityBound();
        TailReplayRejectsOvershootAndWrongState();
        TailBufferQueuesUntilTargetAndReady();
        AuthorityIngressVerifiesBytesAndBinding();
        ClientRuntimeOrdersSnapshotTailAndReady();
        ReadyProofBindsExactTailTarget();
    }

    private static void SnapshotCoordinatorRequiresIdentityAndObservation()
    {
        string source = Source("Multiplayer/Client/Joining/SnapshotContracts.cs");
        string coordinator = Type(source, "SnapshotLoadCoordinator");
        string begin = Method(coordinator, "BeginNativeLoad");
        string complete = Method(coordinator, "CompleteAfterNativeSpawn");
        string identity = Method(coordinator, "ValidateIdentity");
        string observed = Method(coordinator, "ValidateObserved");

        RequireOrdered(begin,
            "ClientStepResult identity = ValidateIdentity(snapshot, binding);",
            "if (identity.IsFailure)",
            "if (capability == null",
            "return ClientStepResult.Terminal(",
            "SnapshotLoadResult native = _loader.LoadNative(",
            "return native != null && native.Succeeded",
            "LoadFailure(native,");
        RequireOrdered(complete,
            "ClientStepResult identity = ValidateIdentity(snapshot, binding);",
            "if (completion == null",
            "SnapshotLoadResult restore = _loader.RestoreDeterministicState(",
            "if (restore == null || !restore.Succeeded)",
            "return ValidateObserved(snapshot);");
        RequireOrdered(identity,
            "if (!binding.Matches(snapshot.Manifest))",
            "if (!_registry.Fingerprint.Equals(snapshot.Manifest.RegistryFingerprint))",
            "if (!_proposals.Fingerprint.Equals(");
        RequireOrdered(observed,
            "IReadOnlySnapshotState observed = _stateProvider.Observe();",
            "if (observed == null)",
            "SnapshotValidationResult validation = _validator.Validate(",
            "validation != null && validation.IsValid");
        RequireAbsent(identity, "_loader.");
        RequireAbsent(identity, "_validator.");
    }

    private static void EpochAdmissionAndTransitionsRemainBound()
    {
        string source = Source("Multiplayer/Client/Session/ClientEpochTransaction.cs");
        string transaction = Type(source, "ClientEpochTransaction");
        string prepare = Method(transaction, "Prepare");
        string complete = Method(transaction, "CompleteAfterNativeSpawn");
        string transition = Method(transaction, "Transition");
        string admit = Method(transaction, "Admit");
        string allowed = Method(transaction, "IsAllowed");

        RequireOrdered(prepare,
            "candidateGeneration < _binding.CanonicalGeneration",
            "ClientEpochBinding candidate = new ClientEpochBinding",
            "ClientStepResult admission = Admit(candidate);",
            "_binding = candidate;",
            "_state = ClientEpochState.Loading;");
        RequireOrdered(admit,
            "candidate.CanonicalGeneration < _binding.CanonicalGeneration",
            "candidate.CanonicalGeneration == _binding.CanonicalGeneration",
            "_binding.HasSameIdentity(candidate)",
            "ClientFailureCode.EpochConflict",
            "if (_state == ClientEpochState.Loading)");
        RequireOrdered(complete,
            "candidate = _binding;",
            "_state != ClientEpochState.Loading",
            "loader.CompleteAfterNativeSpawn(",
            "_state = result.Status == ClientStepStatus.Applied",
            "ClientEpochState.SnapshotValidated");
        RequireOrdered(transition,
            "!ReferenceEquals(_binding, binding)",
            "binding.CanonicalGeneration < _binding.CanonicalGeneration",
            "_state != expected || !IsAllowed(expected, next)");
        RequireOrdered(allowed,
            "(ClientEpochState.SnapshotValidated, ClientEpochState.ReplayingTail)",
            "(ClientEpochState.ReplayingTail, ClientEpochState.Prepared)",
            "(ClientEpochState.Prepared, ClientEpochState.Gameplay)",
            "(_, ClientEpochState.Frozen)",
            "(_, ClientEpochState.Terminal)");
        RequireAbsent(admit, "_binding = candidate;");
    }

    private static void WorldLoadFenceIsOneShotAndCapabilityBound()
    {
        string source = Source("Multiplayer/Client/Session/ClientWorldLoadFence.cs");
        string fence = Type(source, "ClientWorldLoadFence");
        string begin = Method(fence, "BeginSnapshot");
        string spawned = Method(fence, "OnWorldSpawned");

        RequireOrdered(begin,
            "_lifecycle.TryBegin(",
            "WorldLoadLifecycleRole.ClientSnapshot",
            "_capability = result.Capability;",
            "_continuation = continuation;",
            "_completionObserved = false;");
        RequireOrdered(spawned,
            "completion == null",
            "!completion.Capability.Equals(_capability)",
            "_completionObserved",
            "TryMarkWorldLoaded(",
            "generatedWorld: false",
            "TryBeginContinuation(",
            "_completionObserved = true;",
            "continuation.ContinueAfterWorldSpawned(completion);");
        RequireOrdered(spawned,
            "catch",
            "_lifecycle.TryFail(_capability, \"Client snapshot continuation failed.\");");
        Require(Method(fence, "RequireCapability"),
            "_capability ?? throw new InvalidOperationException(");
        RequireAbsent(spawned, "generatedWorld: true");
    }

    private static void TailReplayRejectsOvershootAndWrongState()
    {
        string source = Source("Multiplayer/Client/Joining/ClientTailReplayer.cs");
        string tail = Type(source, "ClientTailReplayer");
        string checkpointType = Type(source, "TailReplayCheckpoint");
        string checkpointConstructor = Constructor(checkpointType, "targetReached");
        string constructor = Constructor(tail, "tailReplayTarget");
        string begin = Method(tail, "BeginReplay");
        string replay = Method(tail, "ReplayFrame");
        string capture = Method(tail, "TryCaptureFinalCheckpoint");
        string createCheckpoint = Method(tail, "CreateCheckpoint");
        string bound = Method(tail, "DoesNotExceedTarget");

        RequireOrdered(checkpointConstructor,
            "Binding.CanonicalGeneration != ReceivedCommitment.CanonicalGeneration",
            "Binding.CanonicalGeneration != AppliedReceipt.CanonicalGeneration",
            "Binding.CanonicalGeneration != TailReplayTarget.CanonicalGeneration",
            "if (TargetReached && !JournalReceiveCursor.CommitmentsEqual(");
        RequireOrdered(constructor,
            "plane.Receiver",
            "plane.Simulator",
            "_tailReplayTarget = tailReplayTarget",
            "plane.Receiver.Commitment.CanonicalGeneration != binding.CanonicalGeneration",
            "!DoesNotExceedTarget(plane.Receiver.Commitment)");
        RequireOrdered(begin,
            "_epoch.Transition(",
            "ClientEpochState.SnapshotValidated",
            "ClientEpochState.ReplayingTail",
            "JournalReceiveCursor.CommitmentsEqual(",
            "_targetReached = true;",
            "_checkpoint = CreateCheckpoint();");
        RequireOrdered(replay,
            "if (_terminal != null)",
            "if (_targetReached)",
            "_epoch.State != ClientEpochState.ReplayingTail",
            "ClientStepResult received = _receiver.Receive(frame);",
            "if (!DoesNotExceedTarget(_receiver.Commitment))",
            "ClientStepResult controls = DrainControls();",
            "_targetReached = JournalReceiveCursor.CommitmentsEqual(",
            "_checkpoint = CreateCheckpoint();");
        RequireOrdered(capture,
            "if (_terminal != null)",
            "!_targetReached || _checkpoint == null || !_checkpoint.TargetReached",
            "checkpoint = _checkpoint;",
            "ClientStepResult.Of(ClientStepStatus.Accepted)");
        RequireOrdered(createCheckpoint,
            "_binding",
            "_receiver.Commitment",
            "_simulator.AppliedReceipt",
            "_tailReplayTarget",
            "_targetReached");
        RequireOrdered(bound,
            "commitment == null",
            "commitment.CanonicalGeneration",
            "if (commitment.FrameOrdinal < _tailReplayTarget.FrameOrdinal)",
            "return commitment.LastPublishedCommandSequence",
            "return commitment.FrameOrdinal == _tailReplayTarget.FrameOrdinal",
            "JournalReceiveCursor.CommitmentsEqual(");
        RequireAbsent(replay, "_receiver.Receive(frame);\n                if (!DoesNotExceedTarget");
    }

    private static void TailBufferQueuesUntilTargetAndReady()
    {
        string source = Source("Multiplayer/Client/Joining/ClientTailReplayer.cs");
        string buffer = Type(source, "ClientTailBuffer");
        string buffered = Type(source, "BufferedAuthorityEnvelope");
        string bufferedConstructor = Constructor(buffered, "exactEnvelopeBytes");
        string constructor = Constructor(buffer, "capacity");
        string bind = Method(buffer, "TryBind");
        string receive = Method(buffer, "TryReceive");
        string release = Method(buffer, "TryReleasePostTail");
        string failure = Method(buffer, "FailLocked");
        string close = Method(buffer, "CloseLocked");
        string terminate = Method(buffer, "Terminate");

        Require(constructor, "if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));");
        RequireOrdered(bind,
            "if (_terminal || _tail != null) return false;",
            "_tail = tail;",
            "_decoder = decoder;",
            "_plane = plane;",
            "return DrainTailLocked();");
        RequireOrdered(receive,
            "if (_terminal) return false;",
            "new BufferedAuthorityEnvelope(",
            "if (_tail == null || !_tail.TargetReached || !_readyReleased)",
            "return EnqueueOrReplayLocked(item);",
            "return _plane.TryReceiveAuthorityEnvelope(");
        RequireOrdered(release,
            "if (_terminal || _tail == null || !_tail.TargetReached)",
            "while (_pending.Count > 0)",
            "_plane.TryReceiveAuthorityEnvelope(",
            "return FailLocked(",
            "_readyReleased = true;");
        RequireOrdered(failure,
            "if (_terminal) return false;",
            "Diagnostics.ProductionLog.LogError(\"[tail-buffer] \" + detail);",
            "return CloseLocked(detail);");
        RequireOrdered(close,
            "_terminal = true;",
            "_pending.Clear();",
            "_tail?.Terminate(detail);",
            "_plane?.TerminateSession(detail);");
        // Closing is not failing. Every caller reaches Terminate through
        // ClientSessionRuntime.Terminate -- leaving a session, releasing the
        // checkpoint, or a failure whose own site already logged its cause --
        // so routing it through FailLocked printed an error for an ordinary
        // "leave session" click and printed two for every real failure.
        RequireOrdered(terminate, "CloseLocked(");
        RequireAbsent(terminate, "FailLocked(");
        RequireAbsent(close, "LogError");
        Require(bufferedConstructor, "new ImmutablePayload(");
        RequireAbsent(receive, "_plane.TryReceiveAuthorityEnvelope(\n                    envelope");
    }

    private static void AuthorityIngressVerifiesBytesAndBinding()
    {
        string decoderSource = Source("Multiplayer/Client/Syncing/AuthorityFrameDecoder.cs");
        string decoder = Type(decoderSource, "AuthorityFrameDecoder");
        string decode = Method(decoder, "Decode");
        RequireOrdered(decode,
            "_codecs.Envelope.TryDecode(",
            "if (!EnvelopesEqual(envelope, verified))",
            "JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(",
            "switch (verified.Kind)",
            "case AuthorityFrameKind.Command:",
            "_codecs.Command.TryDecode(",
            "case AuthorityFrameKind.TickStart:",
            "_codecs.Tick.Start.TryDecode(",
            "_executableTickStart.TryDecode(",
            "case AuthorityFrameKind.TickCompletion:",
            "_codecs.Tick.Completion.TryDecode(",
            "default:",
            "return Invalid(");

        string receiverSource = Source("Multiplayer/Client/Syncing/AuthorityFrameReceiver.cs");
        string receiver = Type(receiverSource, "AuthorityFrameReceiver");
        string receive = Method(receiver, "Receive");
        RequireOrdered(receive,
            "envelope.AuthorityFrame.Frame.CanonicalGeneration != _epoch.CanonicalGeneration",
            "envelope.Binding.Connection.ConnectionGeneration",
            "_epoch.Lease.Connection.ConnectionGeneration",
            "using (_stateGate.EnterReceive())",
            "if (_terminal != null)",
            "!envelope.Binding.Connection.Equals(_epoch.Lease.Connection)",
            "envelope.Binding.CapabilityId != _epoch.Lease.CapabilityId",
            "ClientStepResult received = _cursor.Receive(envelope.AuthorityFrame);",
            "if (received.IsFailure)",
            "_terminal = received;");
        RequireAbsent(receive, "lock (_gate)");
        RequireAbsent(decode, "decoded = ReceivedAuthorityFrame.FromCommand(frame, command);\n                    return");
    }

    private static void ClientRuntimeOrdersSnapshotTailAndReady()
    {
        string source = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string runtime = Type(source, "ClientSessionRuntime");
        string start = Method(runtime, "StartNativeLoad");
        string continuation = Method(runtime, "ContinueAfterWorldSpawned");
        string beginTail = Method(runtime, "BeginTailReplay");
        string ready = Method(runtime, "TryReceiveReadyCommitted");
        // PrepareReady now only chooses the token; the proof is built in
        // PrepareReadyWithToken. The token has to be the one the host minted
        // when it prepared this handoff -- the admission token is a different
        // derivation and ReadyCommitted would never match it.
        string prepare = Method(runtime, "PrepareReadyWithToken");

        RequireOrdered(start,
            "if (_nativeLoadStarted || _continuationCompleted)",
            "_worldLoadFence.BeginSnapshot(",
            "_nativeLoadStarted = true;",
            "_loader.BeginNativeLoad(",
            "_worldLoadFence.Fail(load.Detail);",
            "Terminate(load.Detail);");
        RequireOrdered(continuation,
            "!_nativeLoadStarted || _continuationCompleted",
            "Epoch.CompleteAfterNativeSpawn(",
            "BeginTailReplay()",
            "_continuationCompleted = true;");
        RequireOrdered(beginTail,
            "RequireTransition(_worldLoadFence.AdvanceToTailReplay());",
            "_tail.BeginReplay();",
            "_tailBuffer.TryBind(_tail, _decoder, CommandPlane)");
        RequireOrdered(continuation,
            "catch (Exception exception)",
            "Terminate(",
            "throw;");
        RequireOrdered(ready,
            "_ready.Receive(",
            "if (result.IsFailure",
            "if (result.Status == ClientStepStatus.Duplicate",
            "_tailBuffer.TryReleasePostTail()",
            "_worldLoadFence.CompleteTailReplay();");
        RequireOrdered(prepare,
            "ClientStepResult captured = _tail.TryCaptureFinalCheckpoint(",
            "out TailReplayCheckpoint checkpoint);",
            "if (captured.IsFailure)",
            "new ClientPreparedProofBody(",
            "checkpoint.Binding",
            "checkpoint.AppliedReceipt",
            "checkpoint.ReceivedCommitment",
            "checkpoint.TailReplayTarget",
            "new ClientPreparedProof(",
            "ClientPreparedProof.ComputeProofDigest(",
            "return _handoff.Prepare(",
            "expectedToken);");
        RequireAbsent(prepare, "CommandPlane.Simulator.AppliedReceipt");
        RequireAbsent(prepare, "CommandPlane.ReceivedCommitment");
        RequireAbsent(prepare, "_tail.TailReplayTarget");
    }

    private static void ReadyProofBindsExactTailTarget()
    {
        string handoffSource = Source("Multiplayer/Client/Joining/ClientReadyHandoffService.cs");
        string proof = Type(handoffSource, "ClientPreparedProof");
        string proofConstructor = Constructor(proof, "proofDigest");
        string service = Type(handoffSource, "ClientReadyHandoffService");
        string prepare = Method(service, "Prepare");
        string committed = Method(service, "AdmitCommitted");
        RequireOrdered(proofConstructor,
            "Binding.CanonicalGeneration != AppliedReceipt.CanonicalGeneration",
            "PreparedJournalCommitment.FrameOrdinal",
            "PreparedJournalCommitment.LastPublishedCommandSequence",
            "JournalReceiveCursor.CommitmentsEqual(",
            "ComputeProofDigest(");
        RequireOrdered(prepare,
            "_epoch.State == ClientEpochState.ReplayingTail",
            "proof.Binding.HasSameIdentity(_binding)",
            "AppliedSimulationReceipt.Matches(proof.AppliedReceipt, appliedReceipt)",
            "JournalReceiveCursor.CommitmentsEqual(",
            "_epoch.Transition(",
            "ClientEpochState.ReplayingTail",
            "ClientEpochState.Prepared");
        RequireOrdered(committed,
            "_epoch.State == ClientEpochState.Prepared",
            "_expectedToken.Equals(message.Token)",
            "BindingMatches(proof.Binding)",
            "AppliedSimulationReceipt.Matches(",
            "ClientEpochState.Prepared",
            "ClientEpochState.Gameplay",
            "_committed = message;");
        Require(committed,
            "ClientStepResult.Of(ClientStepStatus.Duplicate)");
        RequireAbsent(prepare, "ClientEpochState.SnapshotValidated");

        string projectionSource = Source(
            "Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs");
        string projection = Type(projectionSource, "AuthenticatedClientSessionProjection");
        string create = Method(projection, "CreatePreload");
        string validateSnapshot = Method(projection, "ValidateSnapshot");
        string preload = Type(projectionSource, "AuthenticatedClientSessionPreload");
        string admission = Method(projection, "ValidateAdmission");
        RequireOrdered(create,
            "ValidateSnapshot(snapshot);",
            "SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;",
            "snapshotGeneration.Value != transfer.SnapshotGeneration.Value",
            "new AuthenticatedClientSessionPreload(");
        RequireOrdered(validateSnapshot,
            "manifest.SnapshotId != transfer.SnapshotId",
            "anchor.CanonicalGeneration != transfer.CanonicalGeneration",
            "Lease.ProposalRegistryFingerprint.Equals(",
            "appliedReceipt.CanonicalGeneration != anchor.CanonicalGeneration");
        RequireOrdered(Method(preload, "CreateStart"),
            "Projection.CreateStart(",
            "loader ?? throw new ArgumentNullException(nameof(loader))",
            "worldLoadFence");
        RequireOrdered(admission,
            "!Lease.LeaseBinding.Equals(Admission.LeaseBinding)",
            "!AppliedSimulationReceipt.Matches(\n                    InitialCheckpoint.AppliedReceipt,\n                    Admission.InitialReceipt)",
            "!CommitmentsEqual(",
            "TailReplayTarget,",
            "Admission.TailReplayTarget)",
            "TailReplayTarget.CanonicalGeneration",
            "TailReplayTarget.FrameOrdinal",
            "TailReplayTarget.LastPublishedCommandSequence");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "client snapshot/tail source is missing: " + path);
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
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Members
                .OfType<MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == methodName));
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
    }

    private static string Constructor(string type, string parameterName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Members
                .OfType<ConstructorDeclarationSyntax>()
                .Any(constructor => constructor.ParameterList.Parameters.Any(parameter =>
                    parameter.Identifier.ValueText == parameterName)));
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
                if (File.Exists(Path.Combine(
                        current.FullName, "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "client snapshot/tail contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "client snapshot/tail contract forbids: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "client snapshot/tail contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
