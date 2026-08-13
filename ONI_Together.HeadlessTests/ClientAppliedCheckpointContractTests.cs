using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientAppliedCheckpointContractTests
{
    internal static int RunCli()
    {
        try
        {
            AppliedCheckpointIsImmutableAndGenerationBound();
            StoreAndGateAreTypedBoundaries();
            JournalCheckpointSourceReplaysExactBytes();
            CoordinatorPersistsBeforeAdvancingMemory();
            Console.WriteLine("PASS client applied checkpoint contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL client applied checkpoint contract: " + error);
            return 1;
        }
    }

    internal static int RunStoreContractCli()
    {
        try
        {
            ClientSimulationStartUsesOneCheckpointInput();
            AuthenticatedProjectionPublishesOneCheckpointInput();
            RestoreValidatorBindsIdentityAndTargetExtension();
            CheckpointCodecIsStrictAndRevisionBound();
            ProductionStoreUsesCasAndRecoverableBackup();
            Console.WriteLine("PASS client checkpoint store contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL client checkpoint store contract: " + error);
            return 1;
        }
    }

    private static void ClientSimulationStartUsesOneCheckpointInput()
    {
        string source = Source("Multiplayer/Client/ClientSessionFactory.cs");
        string type = Type(source, "ClientSimulationStart");
        string constructor = Constructor(type, "initialCheckpoint");
        Require(type, "public ClientAppliedCheckpoint InitialCheckpoint { get; }");
        Require(type, "public JournalPrefixCommitment TailReplayTarget { get; }");
        Require(type, "public ClientSessionCapacities Capacities { get; }");
        RequireAbsent(type, "public AppliedSimulationReceipt InitialReceipt");
        RequireAbsent(type, "public JournalPrefixCommitment InitialJournalCommitment");
        RequireOrdered(constructor,
            "ClientAppliedCheckpoint initialCheckpoint",
            "JournalPrefixCommitment tailReplayTarget",
            "ClientSessionCapacities capacities",
            "InitialCheckpoint = initialCheckpoint",
            "TailReplayTarget = tailReplayTarget",
            "ValidateTailReplayTarget(",
            "InitialCheckpoint.ReceivedCommitment");
        RequireOrdered(source,
            "start.Simulation.InitialCheckpoint.ReceivedCommitment",
            "start.Simulation.InitialCheckpoint.AppliedReceipt",
            "ClientCheckpointRestoreValidator.ValidateForAdmission(");
        RequireAbsent(source, "start.Simulation.InitialReceipt");
        RequireAbsent(source, "start.Simulation.InitialJournalCommitment");
    }

    private static void AuthenticatedProjectionPublishesOneCheckpointInput()
    {
        string source = Source(
            "Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs");
        string type = Type(source, "AuthenticatedClientSessionProjection");
        string constructor = Constructor(type, "initialCheckpoint");
        Require(type, "public ClientAppliedCheckpoint InitialCheckpoint { get; }");
        Require(type, "public JournalPrefixCommitment TailReplayTarget { get; }");
        RequireAbsent(type, "public AppliedSimulationReceipt InitialReceipt");
        RequireAbsent(type, "public JournalPrefixCommitment InitialJournalCommitment");
        RequireOrdered(constructor,
            "ClientAppliedCheckpoint initialCheckpoint",
            "JournalPrefixCommitment tailReplayTarget",
            "InitialCheckpoint = initialCheckpoint",
            "TailReplayTarget = tailReplayTarget",
            "ValidateAdmission();");
        RequireOrdered(Method(type, "CreateStart"),
            "new ClientSimulationStart(",
            "InitialCheckpoint,",
            "TailReplayTarget,",
            "Capacities");
        RequireAbsent(source, "InitialReceipt,");
        RequireAbsent(source, "InitialJournalCommitment,");
    }

    private static void RestoreValidatorBindsIdentityAndTargetExtension()
    {
        string source = Source(
            "Multiplayer/Client/Joining/ClientCheckpointRestoreValidator.cs");
        string type = Type(source, "ClientCheckpointRestoreValidator");
        string validate = Method(type, "ValidateForAdmission");
        Require(type, "public static class ClientCheckpointRestoreValidator");
        RequireOrdered(validate,
            "ClientAppliedCheckpoint checkpoint",
            "ClientEpochBinding epoch",
            "JournalPrefixCommitment tailReplayTarget",
            "ClientAppliedCheckpointIdentity identity",
            "identity.CanonicalGeneration",
            "epoch.CanonicalGeneration",
            "identity.SnapshotId",
            "epoch.SnapshotId",
            "identity.ProposalRegistryFingerprint",
            "epoch.Lease.ProposalRegistryFingerprint",
            "identity.RegistryFingerprint",
            "epoch.Lease.RegistryFingerprint",
            "identity.SnapshotCommitment",
            "epoch.SnapshotCommitment");
        RequireOrdered(validate,
            "tailReplayTarget.CanonicalGeneration",
            "checkpoint.Identity.Peer.Equals(checkpoint.AppliedReceipt.Peer)",
            "tailReplayTarget.FrameOrdinal < checkpoint.ReceivedCommitment.FrameOrdinal",
            "tailReplayTarget.LastPublishedCommandSequence\n                    < checkpoint.ReceivedCommitment.LastPublishedCommandSequence",
            "tailReplayTarget.FrameOrdinal\n                        == checkpoint.ReceivedCommitment.FrameOrdinal",
            "!tailReplayTarget.Equals(checkpoint.ReceivedCommitment)");
    }

    private static void CheckpointCodecIsStrictAndRevisionBound()
    {
        string source = Source("Multiplayer/Common/Persistence/ClientAppliedCheckpointCodec.cs");
        string type = Type(source, "ClientAppliedCheckpointCodec");
        string encode = Method(type, "Encode");
        string decode = Method(type, "TryDecode");
        Require(type, "public sealed class ClientAppliedCheckpointCodec");
        Require(type, "public ImmutablePayload Encode(ClientAppliedCheckpoint checkpoint)");
        Require(type, "out ClientAppliedCheckpoint checkpoint");
        RequireOrdered(encode,
            "writer.Write(Magic)",
            "writer.Write(ProtocolCompatibility.Current)",
            "writer.Write(_schemaVersion)",
            "writer.Write(checkpoint.Revision)",
            "WriteIdentity(writer, checkpoint.Identity)",
            "WriteReceipt(writer, checkpoint.AppliedReceipt)",
            "WriteCommitment(writer, checkpoint.ReceivedCommitment)",
            "WriteTail(writer, checkpoint.PendingJournalTail)",
            "ComputeSha256(body)");
        RequireOrdered(decode,
            "ComputeSha256(body)",
            "reader.ReadUInt32() != Magic",
            "reader.ReadInt32() != ProtocolCompatibility.Current",
            "reader.ReadInt32() != _schemaVersion",
            "long revision = reader.ReadInt64();",
            "if (revision < 0)",
            "ClientAppliedCheckpointIdentity identity = ReadIdentity(reader)",
            "AppliedSimulationReceipt receipt = ReadReceipt(reader)",
            "JournalPrefixCommitment received = ReadCommitment(reader)",
            "ClientPendingJournalTail tail = ReadTail(reader)",
            "stream.Position != stream.Length",
            "new ClientAppliedCheckpoint(");
        Require(source, "Client checkpoint has trailing bytes.");
        Require(source, "Client checkpoint checksum does not match.");
        Require(source, "WriteDigest(writer, payload.Digest);");
    }

    private static void ProductionStoreUsesCasAndRecoverableBackup()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionClientAppliedCheckpointStore.cs");
        string type = Type(source, "ProductionClientAppliedCheckpointStore");
        string read = Method(type, "Read");
        string commit = Method(type, "Commit");
        string clear = Method(type, "Clear");
        Require(type, ": IClientAppliedCheckpointStore");
        Require(type, "ProductionClientAppliedCheckpointStorePath _paths");
        Require(type, "ClientAppliedCheckpointCodec _codec");
        // A checkpoint left by a previous session can never pass Commit's
        // identity CAS -- SnapshotId and SnapshotCommitment are re-cut on every
        // join -- and Clear refuses to touch a foreign one. Without a discard
        // path, a machine's second join dies one tick in. The coordinator must
        // call it at the point the session identity becomes known.
        string discard = Method(type, "DiscardForeign");
        Require(discard, "current.Identity.ExactlyEquals(identity)");
        Require(discard, "DeleteBothSlots();");
        Require(
            Source("Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs"),
            "_store.DiscardForeign(_checkpoint.Identity);");
        RequireOrdered(read,
            "bool currentExists = File.Exists(_paths.CurrentPath)",
            "if (currentExists)",
            "ReadExactFile(",
            "_paths.CurrentPath",
            "if (File.Exists(_paths.PreviousPath))",
            "_paths.PreviousPath");
        RequireOrdered(commit,
            "long expectedRevision",
            "ReadCurrentForCommit()",
            "current.Identity.ExactlyEquals(checkpoint.Identity)",
            "current.ExactlyEquals(checkpoint)",
            "ClientCheckpointCommitResult.AlreadyCommitted(current)",
            "current.Revision != expectedRevision",
            "checkpoint.Revision != expectedRevision + 1",
            "ImmutablePayload encoded = _codec.Encode(checkpoint)",
            "WriteAndVerifyStaging(encoded, checkpoint)",
            "ReplaceCurrentAtomically()",
            "ReadExactFile(",
            "ClientCheckpointCommitResult.Committed(committed)");
        Require(source, "Client checkpoint identity CAS failed.");
        Require(source, "Client checkpoint revision CAS failed.");
        Require(source, "Client checkpoint staging verification failed:");
        Require(source, "Client checkpoint atomic replacement did not preserve bytes.");
        RequireOrdered(clear,
            "current.Identity.ExactlyEquals(identity)",
            "File.Delete(_paths.CurrentPath)",
            "File.Delete(_paths.PreviousPath)",
            "File.Delete(_paths.StagingPath)");
        Require(source, "stream.Flush(true);");
        RequireOrdered(Method(type, "ReplaceCurrentAtomically"),
            "File.Replace(",
            "_paths.StagingPath",
            "_paths.CurrentPath",
            "_paths.PreviousPath",
            "File.Move(_paths.StagingPath, _paths.CurrentPath)");
        RequireOrdered(source,
            "ImmutablePayload staged = ReadBytes(_paths.StagingPath, \"staging\")",
            "bool decodedSuccessfully = _codec.TryDecode(",
            "staged.Equals(encoded)",
            "decoded.ExactlyEquals(expected)");
        Require(source, "Client checkpoint current is invalid:");
    }

    private static void AppliedCheckpointIsImmutableAndGenerationBound()
    {
        string source = Source("Multiplayer/Common/Persistence/ClientAppliedCheckpoint.cs");
        string identity = Type(source, "ClientAppliedCheckpointIdentity");
        string tail = Type(source, "ClientPendingJournalTail");
        string checkpoint = Type(source, "ClientAppliedCheckpoint");
        string identityConstructor = Constructor(identity, "snapshotCommitment");
        string tailConstructor = Constructor(tail, "exactEnvelopeBytes");
        string checkpointConstructor = Constructor(checkpoint, "revision");
        string validate = Method(checkpoint, "Validate");

        Require(identity, "public LogicalPeerId Peer { get; }");
        Require(identity, "public CanonicalEpochGeneration CanonicalGeneration { get; }");
        Require(identity, "public string SnapshotId { get; }");
        Require(identity, "public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }");
        Require(identity, "public SyncRegistryFingerprint RegistryFingerprint { get; }");
        Require(identity, "public JournalPrefixCommitment SnapshotCommitment { get; }");
        RequireAbsent(identity, "set;");
        RequireOrdered(identityConstructor,
            "Peer = peer ?? throw new ArgumentNullException(nameof(peer));",
            "if (canonicalGeneration.Value <= 0)",
            "CanonicalGeneration = canonicalGeneration;",
            "if (string.IsNullOrWhiteSpace(snapshotId))",
            "SnapshotId = snapshotId;",
            "ProposalRegistryFingerprint = proposalRegistryFingerprint",
            "RegistryFingerprint = registryFingerprint",
            "SnapshotCommitment = snapshotCommitment",
            "if (SnapshotCommitment.CanonicalGeneration != CanonicalGeneration)");

        Require(tail, "public IReadOnlyList<ImmutablePayload> ExactEnvelopeBytes => _exactEnvelopeBytes;");
        RequireOrdered(tailConstructor,
            "if (BaseCommitment.CanonicalGeneration != EndCommitment.CanonicalGeneration)",
            "if (exactEnvelopeBytes == null)",
            "_exactEnvelopeBytes = new ImmutablePayload[exactEnvelopeBytes.Count];",
            "new ImmutablePayload(item.ToArray());",
            "if (empty != ClientAppliedCheckpointIdentity.CommitmentsEqual(");
        Require(checkpoint, "public long Revision { get; }");
        RequireAbsent(checkpoint, "Revision++");
        RequireOrdered(validate,
            "Identity.CanonicalGeneration != AppliedReceipt.CanonicalGeneration",
            "Identity.CanonicalGeneration != ReceivedCommitment.CanonicalGeneration",
            "Identity.CanonicalGeneration\n                    != PendingJournalTail.BaseCommitment.CanonicalGeneration",
            "!Identity.Peer.Equals(AppliedReceipt.Peer)",
            "AppliedReceipt.RequiredJournalCommitment",
            "PendingJournalTail.BaseCommitment",
            "ReceivedCommitment, PendingJournalTail.EndCommitment",
            "ReceivedCommitment.FrameOrdinal\n                    < AppliedReceipt.RequiredJournalCommitment.FrameOrdinal");
    }

    private static void StoreAndGateAreTypedBoundaries()
    {
        string checkpointSource = Source("Multiplayer/Common/Persistence/ClientAppliedCheckpoint.cs");
        string store = Type(checkpointSource, "IClientAppliedCheckpointStore");
        RequireOrdered(store,
            "ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity);",
            "ClientCheckpointCommitResult Commit(\n            long expectedRevision,\n            ClientAppliedCheckpoint checkpoint);",
            "void Clear(ClientAppliedCheckpointIdentity identity);");
        Require(checkpointSource, "Committed = 1");
        Require(checkpointSource, "AlreadyCommitted = 2");
        Require(checkpointSource, "Rejected = 3");
        Require(checkpointSource, "public static ClientCheckpointReadResult Missing()");
        Require(checkpointSource, "public static ClientCheckpointCommitResult Rejected(string detail)");
        RequireAbsent(store, "default");
        RequireAbsent(store, "NoOp");

        string gate = Source("Multiplayer/Client/Syncing/ClientSessionStateGate.cs");
        string gateType = Type(gate, "ClientSessionStateGate");
        Require(gateType, "public IDisposable EnterReceive() => Enter();");
        Require(gateType, "public IDisposable EnterApply() => Enter();");
        Require(gateType, "public IDisposable EnterRestore() => Enter();");
        RequireOrdered(Method(gateType, "Enter"),
            "Monitor.Enter(_gate);",
            "return new Lease(_gate);");
        RequireOrdered(Type(gateType, "Lease"),
            "Interlocked.Exchange(ref _gate, null)",
            "Monitor.Exit(gate);");
    }

    private static void JournalCheckpointSourceReplaysExactBytes()
    {
        string source = Source("Multiplayer/Client/Syncing/ClientJournalCheckpointSource.cs");
        string type = Type(source, "ClientJournalCheckpointSource");
        string constructor = Constructor(type, "envelopeCodec");
        string capture = Method(type, "CaptureAfter");
        string restore = Method(type, "RestoreExact");
        RequireOrdered(constructor,
            "_stateGate = stateGate",
            "_cursor = cursor",
            "_decoder = decoder",
            "_envelopeCodec = envelopeCodec");
        RequireOrdered(capture,
            "using (_stateGate.EnterApply())",
            "IReadOnlyList<ReceivedAuthorityFrame> frames = _cursor\n                    .CaptureFramesAfter(appliedCommitment);",
            "ImmutablePayload exact = frame.Frame.CanonicalBytes",
            "DecodeExact(exact, out ReceivedAuthorityFrame replayed)",
            "replayed.Frame.CanonicalBytes.Equals(exact)",
            "new ClientPendingJournalTail(\n                    appliedCommitment, expected, bytes);");
        RequireAbsent(capture, "_cursor.Commitment =");
        RequireOrdered(restore,
            "using (_stateGate.EnterRestore())",
            "_cursor.Commitment, tail.BaseCommitment",
            "foreach (ImmutablePayload exact in tail.ExactEnvelopeBytes)",
            "DecodeExact(",
            "_cursor.Receive(frame)",
            "tail.EndCommitment");
        RequireAbsent(restore, "_cursor = new");
    }

    private static void CoordinatorPersistsBeforeAdvancingMemory()
    {
        string source = Source("Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string type = Type(source, "ClientAppliedCheckpointCoordinator");
        string constructor = Constructor(type, "initialCheckpoint");
        string apply = Method(type, "ApplyMatchedTick");
        string restore = Method(type, "Restore");
        RequireOrdered(constructor,
            "_stateGate = stateGate",
            "_applyCursor = applyCursor",
            "_pendingTicks = pendingTicks",
            "_commands = commands",
            "_journal = journal",
            "_store = store",
            "_checkpoint = initialCheckpoint");
        RequireOrdered(apply,
            "using (_stateGate.EnterApply())",
            "_applyCursor.PrepareCandidate(",
            "_journal.CaptureAfter(",
            "new ClientAppliedCheckpoint(",
            "_store.Commit(_checkpoint.Revision, checkpoint)",
            "ClientCheckpointCommitStatus.Committed",
            "ClientCheckpointCommitStatus.AlreadyCommitted",
            "_applyCursor.CommitCandidate(candidate)",
            "_checkpoint = committed.Checkpoint",
            "ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched)",
            "if (committedMatch.IsFailure)",
            "return committedMatch;",
            "_commands.RemoveCompleted(");
        RequireOrdered(apply,
            "catch (Exception exception)",
            "return PersistenceFailure(",
            "_applyCursor.CommitCandidate(candidate)");
        Require(type, "ClientFailureCode.CheckpointPersistenceFailed");
        RequireOrdered(restore,
            "using (_stateGate.EnterRestore())",
            "_checkpoint.Identity.ExactlyEquals(checkpoint.Identity)",
            "_journal.RestoreExact(",
            "_checkpoint = checkpoint");
        RequireAbsent(apply, "_store = new");
        RequireAbsent(apply, "new SimulationApplyCursor");
        RequireAbsent(apply, "new ClientCommandExecutor");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("client checkpoint source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string Method(string type, string methodName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Members.OfType<MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == methodName));
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
    }

    private static string Constructor(string type, string parameterName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Members.OfType<ConstructorDeclarationSyntax>()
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
            for (DirectoryInfo? current = new(start); current != null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("client checkpoint contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("client checkpoint contract forbids: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "client checkpoint contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
