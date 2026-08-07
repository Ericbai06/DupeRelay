using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Composition
{
    public interface IProductionProposalRegistrationSource
    {
        string SourceId { get; }
        void RegisterProposals(ProposalRegistryBuilder builder);
    }

    public interface IProductionExecutionRegistrationSource
    {
        string SourceId { get; }
        void RegisterExecutions(SyncRegistryBuilder builder);
    }

    public interface IProductionPlannerRegistrationSource
    {
        string SourceId { get; }
        void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder);
    }

    public sealed class ProductionRegistrationSourceBundle
    {
        public IReadOnlyList<IProductionProposalRegistrationSource> Proposals { get; }
        public IReadOnlyList<IProductionExecutionRegistrationSource> Executions { get; }
        public IReadOnlyList<IProductionPlannerRegistrationSource> Planners { get; }
        public IReadOnlyList<string> SourceIds { get; }

        public ProductionRegistrationSourceBundle(
            IEnumerable<IProductionProposalRegistrationSource> proposals,
            IEnumerable<IProductionExecutionRegistrationSource> executions,
            IEnumerable<IProductionPlannerRegistrationSource> planners)
        {
            Proposals = Freeze(proposals, nameof(proposals));
            Executions = Freeze(executions, nameof(executions));
            Planners = Freeze(planners, nameof(planners));
            SourceIds = FreezeSourceIds();
        }

        private static IReadOnlyList<TSource> Freeze<TSource>(
            IEnumerable<TSource> sources,
            string parameter)
            where TSource : class
        {
            if (sources == null) throw new ArgumentNullException(parameter);
            TSource[] copy = sources.ToArray();
            if (copy.Length == 0 || copy.Any(source => source == null))
                throw new ArgumentException(
                    "Each production registration role requires a non-empty source list.",
                    parameter);
            return Array.AsReadOnly(copy);
        }

        private IReadOnlyList<string> FreezeSourceIds()
        {
            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AddSourceIds(Proposals, source => source.SourceId, seen, ids);
            AddSourceIds(Executions, source => source.SourceId, seen, ids);
            AddSourceIds(Planners, source => source.SourceId, seen, ids);
            ids.Sort(StringComparer.Ordinal);
            return Array.AsReadOnly(ids.ToArray());
        }

        private static void AddSourceIds<TSource>(
            IReadOnlyList<TSource> sources,
            Func<TSource, string> getId,
            HashSet<string> seen,
            List<string> ids)
        {
            foreach (TSource source in sources)
            {
                string id = getId(source);
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    throw new ArgumentException(
                        "Production registration source ids must be unique and non-empty.");
                ids.Add(id);
            }
        }
    }

    public sealed class ProductionNativeProposal
    {
        public ProposalRegistryId ProposalId { get; }
        public string CausalKey { get; }
        public ImmutablePayload Payload { get; }

        public ProductionNativeProposal(
            ProposalRegistryId proposalId,
            string causalKey,
            ImmutablePayload payload)
        {
            ProposalId = proposalId
                ?? throw new ArgumentNullException(nameof(proposalId));
            if (string.IsNullOrWhiteSpace(causalKey))
                throw new ArgumentException("Causal key is required.", nameof(causalKey));
            CausalKey = causalKey;
            Payload = payload == null
                ? throw new ArgumentNullException(nameof(payload))
                : new ImmutablePayload(payload.ToArray());
        }
    }

    public interface IProductionNativeProposalSink
    {
        void Submit(
            IProposalRegistration registration,
            ProductionNativeProposal proposal);
    }

    public interface IFreshHostCanonicalRandomSource
    {
        ImmutablePayload CaptureAfterLoadedWorld(
            NativeWorldLoadCompletion completion);
    }

    public enum ProductionNativeIncubationIngressDisposition
    {
        NoInstalledSessionRunOriginal = 1,
        CommandExecutionRunOriginal = 2,
        HostLiveCaptureAndSkipOriginal = 3,
        SkipOriginal = 4
    }

    public interface IProductionNativeIncubationIngressPolicy
    {
        ProductionNativeIncubationIngressDisposition Resolve();
    }

    public enum ProductionNativeSpawnIngressDisposition
    {
        NoInstalledSessionRunOriginal = 1,
        CommandExecutionRunOriginal = 2,
        HostLiveCaptureAndSkipOriginal = 3,
        SkipOriginal = 4
    }

    public interface IProductionNativeSpawnIngressPolicy
    {
        ProductionNativeSpawnIngressDisposition Resolve();
    }

    public enum ProductionNativeProposalIngressDisposition
    {
        NoInstalledSessionRunOriginal = 1,
        CommandExecutionRunOriginal = 2,
        ActiveSubmitAndSkip = 3,
        SkipOriginal = 4
    }

    public interface IProductionNativeProposalIngressPolicy
    {
        ProductionNativeProposalIngressDisposition Resolve();
    }

    public sealed class ProductionNativeRuntimeInputs
    {
        public HarmonyLib.Harmony Harmony { get; }
        public LifecycleRegistry Lifecycles { get; }
        public INativeLifecycleObservationSink LifecycleObservations { get; }
        public INativeWorldLoadCompletionSink WorldLoadCompletions { get; }
        public IHostNativeObservationCapturePort NativeObservations { get; }
        public IProductionNativeIncubationIngressPolicy
            NativeIncubationIngressPolicy { get; }
        public IProductionNativeSpawnIngressPolicy NativeSpawnIngressPolicy { get; }
        public IProductionNativeProposalIngressPolicy ProposalIngressPolicy { get; }
        public NativeMutationGate MutationGate { get; }
        public IPolicyRevisionPlanningPort PolicyRevisions { get; }

        public ProductionNativeRuntimeInputs(
            HarmonyLib.Harmony harmony,
            LifecycleRegistry lifecycles,
            INativeLifecycleObservationSink lifecycleObservations,
            INativeWorldLoadCompletionSink worldLoadCompletions,
            IHostNativeObservationCapturePort nativeObservations,
            IProductionNativeIncubationIngressPolicy
                nativeIncubationIngressPolicy,
            IProductionNativeSpawnIngressPolicy nativeSpawnIngressPolicy,
            IProductionNativeProposalIngressPolicy proposalIngressPolicy,
            NativeMutationGate mutationGate,
            IPolicyRevisionPlanningPort policyRevisions)
        {
            Harmony = harmony ?? throw new ArgumentNullException(nameof(harmony));
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            LifecycleObservations = lifecycleObservations
                ?? throw new ArgumentNullException(nameof(lifecycleObservations));
            WorldLoadCompletions = worldLoadCompletions
                ?? throw new ArgumentNullException(nameof(worldLoadCompletions));
            NativeObservations = nativeObservations
                ?? throw new ArgumentNullException(nameof(nativeObservations));
            NativeIncubationIngressPolicy = nativeIncubationIngressPolicy
                ?? throw new ArgumentNullException(
                    nameof(nativeIncubationIngressPolicy));
            NativeSpawnIngressPolicy = nativeSpawnIngressPolicy
                ?? throw new ArgumentNullException(nameof(nativeSpawnIngressPolicy));
            ProposalIngressPolicy = proposalIngressPolicy
                ?? throw new ArgumentNullException(nameof(proposalIngressPolicy));
            MutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
            PolicyRevisions = policyRevisions
                ?? throw new ArgumentNullException(nameof(policyRevisions));
        }
    }

    public sealed class ProductionSemanticSnapshotRuntimeInputs
    {
        public SyncRegistry Executions { get; }
        public ProposalRegistry Proposals { get; }
        public SyncPatchRegistry PatchRegistry { get; }
        public SyncRegistryFingerprint PlannerRegistryFingerprint { get; }

        public ProductionSemanticSnapshotRuntimeInputs(
            SyncRegistry executions,
            ProposalRegistry proposals,
            SyncPatchRegistry patchRegistry,
            SyncRegistryFingerprint plannerRegistryFingerprint)
        {
            Executions = executions ?? throw new ArgumentNullException(nameof(executions));
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            PatchRegistry = patchRegistry
                ?? throw new ArgumentNullException(nameof(patchRegistry));
            PlannerRegistryFingerprint = plannerRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(plannerRegistryFingerprint));
        }
    }

    public interface IProductionNativeRuntime :
        ICanonicalNativeSimulationExecutionPort
    {
        ProductionRegistrationSourceBundle RegistrationSources { get; }
        SyncPatchRegistry PatchRegistry { get; }
        INativeWorldLoadPort WorldLoads { get; }
        IOriginalWorldLoadPort OriginalWorldLoads { get; }
        IFreshHostNativeWorldLoadPort FreshHostWorldLoads { get; }
        IFreshHostCanonicalRandomSource FreshHostCanonicalRandom { get; }
        ISnapshotArtifactPort SnapshotArtifacts { get; }
        ISaveArtifactCatalogPort SaveArtifactCatalog { get; }
        ICanonicalNativeSaveObservationSource NativeSaveObservations { get; }
        IActiveSimulationWorldSource ActiveWorlds { get; }
        IReadOnlyWorldSnapshotStatePort SnapshotState { get; }
        IIncubationPendingLifecyclePort PendingIncubations { get; }
        IProductionPresentationPort Presentation { get; }
        ICanonicalNativeStepPlanPort NativeStepPlans { get; }
        ICanonicalNativeSimulationStatePort NativeSimulationState { get; }
        IPreGenerationNativeTickFactsSource PreGenerationNativeTickFacts { get; }

        void BindPreGenerationNativeTickActivationPump(
            IPreGenerationNativeTickActivationPump activationPump);

        ISemanticSnapshotSealSource CreateSemanticSnapshotSealSource(
            ProductionSemanticSnapshotRuntimeInputs inputs);

        void BindProposalIngress(
            ProposalRegistry proposals,
            IProductionNativeProposalSink proposalSink);

        void Install(ISimulationLoopSink simulationLoop);

        void Teardown();
    }

    public static class ProductionNativeRuntimeFactory
    {
        public static IProductionNativeRuntime Create(
            ProductionNativeRuntimeInputs inputs)
            => new Native.NativeProductionNativeRuntime(
                inputs ?? throw new ArgumentNullException(nameof(inputs)));
    }
}
