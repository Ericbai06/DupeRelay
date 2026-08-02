using System;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionPreRootComposition
    {
        internal ProductionProcessIdentityGraph Identities { get; }
        internal ProductionProtocolGraph Protocol { get; }
        internal ProductionGenerationSlots Generation { get; }
        internal ProductionGenerationRootCompositionResult GenerationComposition
            { get; }

        private ProductionPreRootComposition(
            ProductionProcessIdentityGraph identities,
            ProductionProtocolGraph protocol,
            ProductionGenerationSlots generation,
            ProductionGenerationRootCompositionResult generationComposition)
        {
            Identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
            Protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            Generation = generation
                ?? throw new ArgumentNullException(nameof(generation));
            GenerationComposition = generationComposition
                ?? throw new ArgumentNullException(nameof(generationComposition));
        }

        internal static ProductionPreRootComposition Compose(Harmony harmony)
            => ComposeCore(harmony, null);

        internal static ProductionPreRootComposition Compose(
            Harmony harmony,
            ProductionBuildFacts buildFacts)
        {
            if (buildFacts == null)
                throw new ArgumentNullException(nameof(buildFacts));
            return ComposeCore(harmony, buildFacts);
        }

        private static ProductionPreRootComposition ComposeCore(
            Harmony harmony,
            ProductionBuildFacts buildFacts)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            ProductionProcessIdentityGraph identities =
                ProductionProcessIdentityGraph.Create();
            IProductionNativeRuntime native;
            try
            {
                native = ProductionNativeRuntimeFactory.Create(
                    identities.CreateNativeInputs(harmony));
            }
            catch (Exception exception)
            {
                throw new ProductionPreRootCompositionException(
                    "game-bridge.u59.runtime",
                    "u59_production_native_runtime_unavailable",
                    exception);
            }
            identities.BindNative(native);
            ProductionProtocolGraph protocol;
            try
            {
                protocol = buildFacts == null
                    ? ProductionProtocolGraph.Freeze(native)
                    : ProductionProtocolGraph.Freeze(native, buildFacts);
            }
            catch (Exception exception)
            {
                throw new ProductionPreRootCompositionException(
                    "process-topology.catalog-policy",
                    "production_catalog_or_policy_freeze_failed",
                    exception);
            }
            var generation = new ProductionGenerationSlots();
            generation.CanonicalWire.BindSessionControl(generation.Control);
            ProductionGenerationRootCompositionResult generationComposition =
                ProductionGenerationRootComposition.Compose(
                    new ProductionGenerationRootEvidence(
                        identities, protocol, generation));
            return new ProductionPreRootComposition(
                identities,
                protocol,
                generation,
                generationComposition);
        }
    }

    internal sealed class ProductionProcessIdentityGraph
    {
        internal LifecycleRegistry Lifecycles { get; }
        internal ProductionNativeLifecycleObservationSink LifecycleObservations
            { get; }
        internal BootstrapWorldLifecycleEventSink WorldEvents { get; }
        internal ProductionWorldLoadCompletionRouter WorldLoadCompletions { get; }
        internal HostAuthoritySessionSlot HostSession { get; }
        internal RuntimeRoleSlot Roles { get; }
        internal NativeMutationGate Mutations { get; }
        internal AuthoritativePolicyRevisionPlanningPort PolicyRevisions { get; }

        private ProductionProcessIdentityGraph(
            LifecycleRegistry lifecycles,
            ProductionNativeLifecycleObservationSink lifecycleObservations,
            BootstrapWorldLifecycleEventSink worldEvents)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            LifecycleObservations = lifecycleObservations
                ?? throw new ArgumentNullException(nameof(lifecycleObservations));
            WorldEvents = worldEvents
                ?? throw new ArgumentNullException(nameof(worldEvents));
            WorldLoadCompletions = new ProductionWorldLoadCompletionRouter(
                WorldEvents);
            HostSession = new HostAuthoritySessionSlot();
            Roles = new RuntimeRoleSlot();
            Mutations = new NativeMutationGate();
            PolicyRevisions = new AuthoritativePolicyRevisionPlanningPort();
        }

        internal static ProductionProcessIdentityGraph Create()
        {
            var events = new ProductionLifecycleEventLedger();
            var allocator = new EntityIdAllocator();
            var lifecycles = new LifecycleRegistry(allocator, events);
            return new ProductionProcessIdentityGraph(
                lifecycles,
                new ProductionNativeLifecycleObservationSink(lifecycles),
                new BootstrapWorldLifecycleEventSink());
        }

        internal ProductionNativeRuntimeInputs CreateNativeInputs(Harmony harmony)
            => new ProductionNativeRuntimeInputs(
                harmony,
                Lifecycles,
                LifecycleObservations,
                WorldLoadCompletions,
                HostSession,
                new ProductionNativeIncubationIngressPolicy(Mutations),
                new ProductionNativeSpawnIngressPolicy(Mutations),
                new ProductionNativeProposalIngressPolicy(Mutations),
                Mutations,
                PolicyRevisions);

        internal void BindNative(IProductionNativeRuntime native)
        {
            if (native == null) throw new ArgumentNullException(nameof(native));
            WorldEvents.Bind(native.FreshHostCanonicalRandom);
        }
    }

    internal sealed class ProductionProtocolGraph
    {
        internal IProductionNativeRuntime NativeRuntime { get; }
        internal ICanonicalNativeLayoutPort NativeLayout { get; }
        internal FrozenProductionCommandCatalog Catalogs { get; }
        internal ProductionProtocolCodecs Codecs { get; }
        internal ProductionBuildFacts BuildFacts { get; }
        internal P13FrozenBootstrapPolicy Policy { get; }
        internal ISemanticSnapshotSealSource SemanticSeals { get; }

        private ProductionProtocolGraph(
            IProductionNativeRuntime nativeRuntime,
            FrozenProductionCommandCatalog catalogs,
            ProductionProtocolCodecs codecs,
            ProductionBuildFacts buildFacts)
        {
            NativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            NativeLayout = nativeRuntime.NativeSimulationState
                as ICanonicalNativeLayoutPort;
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            Codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
            BuildFacts = buildFacts
                ?? throw new ArgumentNullException(nameof(buildFacts));
            Policy = P13FrozenBootstrapPolicy.Freeze(
                BuildFacts, Catalogs, Codecs, NativeRuntime);
            SemanticSeals = NativeRuntime.CreateSemanticSnapshotSealSource(
                new ProductionSemanticSnapshotRuntimeInputs(
                    Catalogs.Executions,
                    Catalogs.Proposals,
                    NativeRuntime.PatchRegistry,
                    Catalogs.Planners.Fingerprint));
        }

        internal static ProductionProtocolGraph Freeze(
            IProductionNativeRuntime nativeRuntime)
            => Freeze(nativeRuntime, ProductionBuildFacts.Capture());

        internal static ProductionProtocolGraph Freeze(
            IProductionNativeRuntime nativeRuntime,
            ProductionBuildFacts buildFacts)
        {
            if (buildFacts == null)
                throw new ArgumentNullException(nameof(buildFacts));
            return new ProductionProtocolGraph(
                nativeRuntime,
                new ProductionCommandCatalog(
                    nativeRuntime?.RegistrationSources).Freeze(),
                ProductionProtocolCodecsFactory.Create(),
                buildFacts);
        }
    }

    internal sealed class ProductionGenerationSlots
    {
        private readonly object _assemblyGate = new object();
        private ProductionGenerationAssemblyProviderBinding _assembly;

        internal GenerationSimulationLoopBindingSlot Loop { get; } = new();
        internal P13SessionControlSlot Control { get; } = new();
        internal P13CanonicalWireIngressSlot CanonicalWire { get; } = new();
        internal P13SessionTerminationSlot Termination { get; } = new();
        internal P13GenerationSessionFactoriesSlot SessionFactories { get; } = new();
        internal P13LocalAuthorityIdentitySlot LocalAuthority { get; } = new();
        internal P13SealedArtifactLifecycle Artifacts { get; } = new();
        internal HostAuthorityLifecycleBindingSlot HostLifecycle { get; } = new();
        internal ProductionProcessTransportBindingSlot Transport { get; } = new();

        internal bool HasOperationalAssembly
        {
            get
            {
                lock (_assemblyGate)
                    return _assembly != null;
            }
        }

        internal System.Collections.Generic.IReadOnlyList<string>
            RequiredOperationalProviderIds
            => ProductionGenerationAssemblyProviderIds.All;

        internal System.Collections.Generic.IReadOnlyList<string>
            MissingOperationalProviderIds
        {
            get
            {
                lock (_assemblyGate)
                    return _assembly == null
                        ? ProductionGenerationAssemblyProviderIds.All
                        : Array.Empty<string>();
            }
        }

        internal ProductionGenerationAssemblyProviderBinding
            RequireOperationalAssemblyBinding()
        {
            lock (_assemblyGate)
            {
                return _assembly
                    ?? throw new ProductionGenerationAssemblyCompositionException(
                        ProductionGenerationAssemblyProviderIds.All);
            }
        }

        internal void BindOperationalAssembly(
            ProductionGenerationAssemblyProviders providers)
        {
            if (providers == null) throw new ArgumentNullException(nameof(providers));
            lock (_assemblyGate)
            {
                if (_assembly != null)
                    throw new InvalidOperationException(
                        "The production generation assembly is already bound.");
                _assembly = ProductionGenerationAssemblyProviderBinding.Create(
                    providers,
                    new P13GenerationProcessSlots(
                        Loop,
                        Control,
                        SessionFactories),
                    Termination);
            }
        }
    }

    internal sealed class ProductionPreRootCompositionException
        : InvalidOperationException
    {
        internal string Seam { get; }
        internal string DetailId { get; }

        internal ProductionPreRootCompositionException(
            string seam,
            string detailId,
            Exception inner)
            : base("Pre-root production composition failed at " + seam + ".", inner)
        {
            Seam = string.IsNullOrWhiteSpace(seam)
                ? throw new ArgumentException("Composition seam is required.", nameof(seam))
                : seam;
            DetailId = string.IsNullOrWhiteSpace(detailId)
                ? throw new ArgumentException(
                    "Composition detail id is required.", nameof(detailId))
                : detailId;
        }
    }
}
