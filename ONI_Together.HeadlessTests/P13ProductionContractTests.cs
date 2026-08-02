namespace ONI_Together.HeadlessTests;

internal static class P13ProductionContractTests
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
            "\"Registration \" + registration?.Id + \" failed validation: \"");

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

    internal static void U59NativeLayoutManifestTransitionAndSchemaFailClosed()
    {
        string manifest = Source("Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutManifest.cs");
        string transition = Source("Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutTransition.cs");
        string guards = Source("Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutSinkGuards.cs");
        string context = Source("Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProducerContext.cs");

        Require(manifest, "public sealed class U59NativeLayoutManifest");
        Require(manifest, "public const int SchemaVersion = 2;");
        Require(manifest, "public ImmutablePayload CanonicalBody { get; }");
        Require(manifest, "public ImmutableDigest Digest => CanonicalBody.Digest;");
        RequireOrdered(manifest,
            "internal U59NativeLayoutManifest(",
            "assemblyFingerprint",
            "canonicalGeneration.Value <= 0",
            "layoutEpoch <= 0",
            "_registrations.Length == 0",
            "registration.GlobalOrder != index",
            "Duplicate U59 native layout stable key is terminal.");
        RequireOrdered(manifest,
            "internal static U59NativeLayoutManifest DecodeCanonical(",
            "reader.ReadInt32() != SchemaVersion",
            "U59 native layout manifest schema is unsupported.",
            "count <= 0 || count > 1_000_000",
            "cursorLength <= 0",
            "stream.Position != stream.Length",
            "U59 native layout manifest has trailing bytes.");
        RequireOrdered(manifest,
            "internal static void DecodeNativeStateLayout(",
            "reader.ReadByte()",
            "firstTick > 1",
            "layoutLength <= 0",
            "Decode(new ImmutablePayload",
            "U59 native state has trailing bytes.");
        Require(manifest, "U59 native layout snapshot cursor shape is invalid.");
        Require(manifest, "U59 native layout cursor payload has trailing bytes.");

        Require(transition, "public sealed class U59NativeLayoutTransition");
        RequireOrdered(transition,
            "canonicalGeneration.Value <= 0",
            "priorLayoutEpoch <= 0",
            "successorLayoutEpoch != priorLayoutEpoch + 1",
            "globalCutSequence <= 0",
            "priorManifestDigest");
        Require(transition, "public sealed class U59NativeLayoutPort");
        Require(transition, "public void BindFreshTransaction(");
        Require(transition, "public U59NativeLayoutManifest SealFresh(");
        Require(transition, "A fresh U59 layout can seal only once.");
        Require(transition, "public U59NativeLayoutManifest RequireClientLayout(");
        Require(transition, "Client U59 native layout identity is not exact.");
        Require(transition, "public U59NativeLayoutTransitionScope BeginSuccessor(");
        Require(transition, "public U59NativeLayoutManifest SealSuccessor(");
        Require(transition, "scope.Consumed");
        Require(transition, "U59 layout transition scope is stale or already consumed.");

        Require(guards, "public U59NativeLayoutRegistration Validate(");
        RequireOrdered(guards,
            "RequireRegisteredTarget(",
            "new U59NativeLayoutRegistration(");
        Require(guards, "public void Record(");
        RequireOrdered(guards,
            "_guards.Validate(",
            "_stableKeys.Add",
            "_registrations.Add",
            "U59NativeLayoutRegistration.Decode(");
        RequireAbsent(guards, "U59NativeLayoutSinkStage");
        RequireAbsent(guards, "U59NativeLayoutSinkPermit");
        RequireAbsent(guards, "EnterStateMachineSink");
        RequireAbsent(guards, "EnterBucketGroupSink");
        RequireAbsent(guards, "CompleteBucketGroupSink");

        Require(context, "public sealed class U59NativeLayoutProducerTargetCatalog");
        Require(context, "target.ContainsGenericParameters");
        Require(context, "U59 native layout production requires a closed MethodInfo target.");
        Require(context, "Unknown or unregistered U59 native layout producer target.");
        Require(context, "U59NativeLayoutObservationKind.BucketRegistration");
        Require(context, "public bool IsSimulationRate => Rate >= 3 && Rate <= 7;");
        Require(context, "public bool IsRenderRate => Rate >= 0 && Rate <= 2;");
        Require(context, "public string BucketType");
        RequireAbsent(context, "ProducerSlot");
        RequireAbsent(context, "UpdateTableIndex");
        RequireAbsent(context, "ActionOrdinal");
        RequireAbsent(context, "BucketCount");
        RequireAbsent(manifest, "ProducerSlot");
        RequireAbsent(manifest, "UpdateTableIndex");
        RequireAbsent(manifest, "ActionOrdinal");
        RequireAbsent(manifest, "BucketCount");
        RequireAbsent(guards, "U59NativeLayoutSinkStage");
        RequireAbsent(guards, "U59NativeLayoutSinkPermit");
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
        Require(topology, "u59.native-layout.manifest-provider");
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
