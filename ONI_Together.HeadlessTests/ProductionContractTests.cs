namespace ONI_Together.HeadlessTests;

internal static class ProductionContractTests
{
    internal static void CommonSyncRegistryFreezeAndTypedValidation()
    {
        string registry = Source("Multiplayer/Common/Syncing/SyncRegistry.cs");
        string proposal = Source("Multiplayer/Common/Syncing/ProposalRegistry.cs");
        string registration = Source("Multiplayer/Common/Syncing/SyncRegistration.cs");

        Require(registry, "public sealed class SyncRegistryBuilder");
        Require(registry, "private bool _frozen");
        RequireOrdered(registry,
            "RequireMutable();",
            "ValidateNew(registration);",
            "_byId.Add(registration.Id, registration);",
            "_byKind.Add(registration.Kind, registration);");
        RequireOrdered(registry,
            "public SyncRegistry Freeze()",
            "RequireMutable();",
            "if (_byId.Count == 0)",
            "SyncCommandDescriptorValidator.ValidateAll(registrations);",
            "_frozen = true;");
        Require(registry, "Registry builder was already frozen.");
        Require(registry, "public bool TryDecode(");
        Require(registry, "Command registry id is absent from the frozen registry.");
        Require(registry, "return registration.DecodePayload(encoded, out payload, out error);");

        RequireOrdered(registry,
            "public static RegistrationValidationResult Validate(ISyncRegistration registration)",
            "ValidateBasic(registration);",
            "descriptor.BindingKey",
            "handlerIds.Add(descriptor.HandlerId)",
            "bindingFingerprints.Add(descriptor.BindingFingerprint)",
            "contractFingerprints.Add(registration.ContractFingerprint)");
        Require(registry, "Registration fingerprint does not match its canonical identity.");
        Require(registry, "RegistrationValidationResult.Invalid(exception.Message)");
        Require(registry,
            "\"Registration \" + registration?.Id + \"failed validation: \"");

        Require(registration, "where TPayload : ICommandPayload");
        Require(registration, "where TTarget : IResolvedSyncTarget");
        Require(registration, "A command payload type cannot also implement ICommandProposal.");
        RequireOrdered(registration,
            "public bool DecodePayload(",
            "encoded == null || encoded.Length > MaximumPayloadBytes",
            "TryDecode(encoded, out TPayload typed, out error)",
            "typed == null");
        RequireOrdered(registration,
            "public ImmutablePayload EncodePayload(ICommandPayload payload)",
            "payload is TPayload typed",
            "_binding.Payload.Command.Codec.Encode(typed)",
            "encoded.Length > MaximumPayloadBytes");
        RequireOrdered(registration,
            "public bool ResolveTarget(",
            "!(payload is TPayload typedPayload)",
            "target.Scope != Scope",
            "!Enum.IsDefined(typeof(TargetResolutionFailure), failure)",
            "typed.TargetId == null",
            "typed.TargetId.Equals(target)");
        RequireOrdered(registration,
            "public CommandExecutionResult Execute(",
            "context == null",
            "!(payload is TPayload typedPayload)",
            "!(resolvedTarget is TTarget typedTarget)",
            "context.Command.RegistryId",
            "context.Command.Kind != Kind",
            "context.Command.Scope != Scope",
            "typedTarget.TargetId.Equals(context.Command.Target)",
            "Typed command executor returned no result.");

        Require(proposal, "public sealed class ProposalRegistryBuilder");
        Require(proposal, "private bool _frozen");
        RequireOrdered(proposal,
            "public ProposalRegistryBuilder Add(IProposalRegistration registration)",
            "RequireMutable();",
            "ValidateBasicRegistration(registration);",
            "_registrations.ContainsKey(registration.Id)",
            "_contractFingerprints.Contains(registration.ContractFingerprint)");
        RequireOrdered(proposal,
            "public ProposalRegistry Freeze(SyncRegistry executionRegistry)",
            "executionRegistry == null",
            "RequireMutable();",
            "if (_registrations.Count == 0)",
            "ValidateRegistration(registration, executionRegistry)",
            "ExecutionRegistryFingerprint");
        Require(proposal, "Proposal registry builder was already frozen.");
        Require(proposal, "Unknown allowed execution registration");
        Require(proposal, "Proposal and execution authority policy must match");
        Require(proposal, "Allowed execution registrations must be sorted canonically.");
        Require(proposal, "public bool TryDecode(");
        Require(proposal, "Proposal registry id is absent from the frozen registry.");
        Require(proposal, "Proposal decoder returned no value.");
    }

    internal static void NativeLayoutManifestTransitionAndSchemaFailClosed()
    {
        string manifest = Source("Multiplayer/GameBridge/Native/Simulation/NativeLayoutManifest.cs");
        string transition = Source("Multiplayer/GameBridge/Native/Simulation/NativeLayoutTransition.cs");
        string simulation = Source("Multiplayer/GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort.cs");

        Require(manifest, "public sealed class NativeLayoutManifest");
        Require(manifest, "public const int SchemaVersion = 3;");
        Require(manifest, "public const int SchemaVersion = 5;");
        Require(manifest, "LiveBucketGraph");
        Require(manifest, "FromLiveBucketGraph(");
        Require(manifest, "public ImmutablePayload CanonicalBody { get; }");
        Require(manifest, "public ImmutableDigest Digest => CanonicalBody.Digest;");
        RequireOrdered(manifest,
            "internal NativeLayoutManifest(",
            "assemblyFingerprint",
            "canonicalGeneration.Value <= 0",
            "layoutEpoch <= 0",
            "_registrations.Length == 0",
            "registration.GlobalOrder != index",
            "Duplicate native layout stable key is terminal.");
        RequireOrdered(manifest,
            "private byte[] EncodeBody()",
            "writer.Write(SchemaVersion);",
            "writer.Write(_registrations.Length);",
            "internal static NativeLayoutManifest DecodeCanonical(",
            "reader.ReadInt32() != SchemaVersion",
            "native layout manifest schema is unsupported.",
            "count <= 0 || count > 1_000_000",
            "stream.Position != stream.Length",
            "native layout manifest has trailing bytes.");
        RequireOrdered(manifest,
            "writer.Write(manifestBytes.Length);",
            "writer.Write(manifestBytes);",
            "writer.Write(cursorBytes.Length);",
            "writer.Write(cursorBytes);");
        Require(manifest, "native layout snapshot cursor shape is invalid.");
        Require(manifest, "native layout cursor payload has trailing bytes.");

        Require(transition, "public sealed class NativeLayoutTransition");
        RequireOrdered(transition,
            "canonicalGeneration.Value <= 0",
            "priorLayoutEpoch <= 0",
            "successorLayoutEpoch != priorLayoutEpoch + 1",
            "globalCutSequence <= 0",
            "priorManifestDigest");
        Require(transition, "public sealed class NativeLayoutPort");
        Require(transition, "BindLiveManifestProvider(");
        Require(transition, "RequireLiveManifestProviderLocked");
        Require(transition, "public NativeLayoutManifest SealFresh(");
        Require(transition,
            "A fresh Native layout can only be reused for the exact sealed generation.");
        Require(transition, "public NativeLayoutManifest RequireClientLayout(");
        Require(transition, "Client native layout identity is not exact.");
        // A joiner adopts the host's layout at assembly time -- its own world
        // is still inside the snapshot, unloaded -- and the live graph is held
        // to that layout later, in Restore, once the world has spawned. Both
        // halves are pinned so neither can quietly go missing.
        Require(transition, "_current = snapshotManifest;");
        Require(simulation, "current.RequireSameIdentity(snapshotManifest);");
        // Cursor shape is the structural half of the layout and is reproduced
        // by loading the save, so it stays a precondition of the restore.
        // Per-slot bucket identity is not reproducible across two loads --
        // transient state-machine instances register and unregister as
        // creatures act -- so it cannot gate a join. Pinning its absence keeps
        // it from being reinstated without the evidence being revisited.
        Require(simulation, "_layout.ValidateCursorShape(current, cursors);");
        RequireAbsent(simulation, "ValidateLiveBucketLayout(current);");
        Require(transition, "public NativeLayoutTransitionScope BeginSuccessor(");
        Require(transition, "public NativeLayoutManifest SealSuccessor(");
        Require(transition, "scope.Consumed");
        Require(transition, "Native layout transition scope is stale or already consumed.");
        Require(simulation, "private NativeLayoutManifest BuildLiveManifest(");
        Require(simulation, "groups.Count != 5");
        Require(simulation, "<name>k__BackingField");
        Require(simulation, "ValidateLiveBucketLayout(");
        Require(simulation, "private const int SnapshotSchemaVersion = 4;");
        RequireAbsent(manifest, "ProducerSlot");
        RequireAbsent(manifest, "UpdateTableIndex");
        RequireAbsent(manifest, "ActionOrdinal");
        RequireAbsent(manifest, "BucketCount");
        RequireAbsent(transition, "NativeLayoutProducer");
        RequireAbsent(transition, "ProducerIngress");
    }

    internal static void ProductionTopologyUsesStructuredTerminalOneShotGuards()
    {
        string terminal = Source("Multiplayer/Integration/Bootstrap/ProductionCompositionTerminal.cs");
        string topology = Source("Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string composition = Source("Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string bootstrap = Source("Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");

        RequireOrdered(terminal,
            "public enum ProductionCompositionTerminalCode",
            "DuplicateCreate = 1",
            "DuplicateInstall = 2",
            "AlreadyTornDown = 3",
            "NativeRuntimeUnavailable = 4",
            "NativeLayoutProviderUnavailable = 5",
            "RootCompositionIncomplete = 6");
        Require(terminal, "public ProductionCompositionTerminalCode Code { get; }");
        Require(terminal, "public string Seam { get; }");
        Require(terminal, "public string DetailId { get; }");
        Require(terminal, "Production composition is terminal: ");

        Require(topology, "private static bool _createConsumed;");
        RequireOrdered(topology,
            "if (_createConsumed)",
            "ProductionCompositionTerminalCode.DuplicateCreate",
            "_createConsumed = true;");
        RequireOrdered(topology,
            "if (_tornDown)",
            "ProductionCompositionTerminalCode.AlreadyTornDown",
            "if (_installed)",
            "ProductionCompositionTerminalCode.DuplicateInstall",
            "if (!_graph.IsRootComplete)",
            "ProductionCompositionTerminalCode.RootCompositionIncomplete");
        Require(topology, "ProductionCompositionTerminalCode.NativeRuntimeUnavailable");
        Require(topology, "ProductionCompositionTerminalCode.NativeLayoutProviderUnavailable");
        Require(topology, "native.native-layout.manifest-provider");
        Require(topology, "ProductionGenerationAssemblyCompositionException.CompositionSeam");
        Require(composition, "generation_assembly_providers_not_composed");
        RequireOrdered(topology,
            "if (_tornDown)",
            "return;",
            "_tornDown = true;",
            "_graph.Teardown();");
        Require(topology, "production_graph_install_is_one_shot");
        Require(topology, "_nativeRuntime.Install(_loop);");
        Require(topology, "_nativeRuntime.Teardown();");

        RequireOrdered(bootstrap,
            "if (_root != null || _configuration != null)",
            "Multiplayer bootstrap configuration is immutable once supplied.",
            "_configuration = configuration;");
        RequireOrdered(bootstrap,
            "if (_root != null)",
            "Multiplayer runtime bootstrap is already installed.",
            "_root = configuration.Install();");
        RequireOrdered(bootstrap,
            "public static void Teardown()",
            "configuration?.Teardown();",
            "_root = null;",
            "_configuration = null;");
        Require(bootstrap, "Typed multiplayer bootstrap configuration was not supplied.");
    }

    private static string Source(string relativePath)
    {
        string root = FindRepositoryRoot();
        string path = Path.Combine(root, "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new InvalidOperationException("could not locate ONI_Together repository root");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract is forbidden: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    $"source contract is missing or out of order: {token}");
            previous = current;
        }
    }
}
