using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal interface IP13GenerationPublicationReservation : IDisposable
    {
        void Commit();
    }

    internal interface IP13GenerationPublicationPort
    {
        IP13GenerationPublicationReservation PrepareFreshHost(
            P13FreshGenerationPublication publication);

        IP13GenerationPublicationReservation PrepareClient(
            P13ClientGenerationPublication publication);

        void ClearExact(CanonicalEpochGeneration generation);
    }

    public interface IP13ClientSnapshotActivationFactory
    {
        P13ClientSnapshotActivation Create(
            P13ClientSnapshotAssemblyMaterial material,
            GenerationSimulationAggregate simulation);
    }

    public sealed class P13ClientSnapshotActivation
    {
        public ClientSessionStart Start { get; }
        public P13VerifiedClientGenerationMaterial VerifiedMaterial { get; }
        public SnapshotLoadCoordinator Loader => Start.Epoch.Loader;
        public ClientWorldLoadFence WorldLoadFence => Start.Epoch.WorldLoadFence;
        private readonly System.Action _clear;

        private P13ClientSnapshotActivation(
            ClientSessionStart start)
        {
            Start = start ?? throw new ArgumentNullException(nameof(start));
            VerifiedMaterial = new P13VerifiedClientGenerationMaterial(start);
        }

        internal P13ClientSnapshotActivation(
            ClientSessionStart start,
            System.Action clear)
            : this(start)
        {
            if (clear == null)
                throw new ArgumentNullException(nameof(clear));
            _clear = clear;
        }

        internal void ClearExact()
        {
            if (_clear == null)
                throw new InvalidOperationException(
                    "Client snapshot activation has no exact clear boundary.");
            _clear();
        }
    }

    internal sealed class P13GenerationPublicationRuntime
    {
        internal ProductionP13SessionControl Control { get; }
        internal GenerationSimulationAggregate Simulation { get; }
        internal U59NativeLayoutManifest NativeLayout { get; }

        internal P13GenerationPublicationRuntime(
            ProductionP13SessionControl control,
            GenerationSimulationAggregate simulation,
            U59NativeLayoutManifest nativeLayout)
        {
            Control = control ?? throw new ArgumentNullException(nameof(control));
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
            NativeLayout = nativeLayout
                ?? throw new ArgumentNullException(nameof(nativeLayout));
        }
    }

    internal sealed class P13FreshGenerationPublication
    {
        internal P13FreshGenesisPublicationMaterial Genesis { get; }
        internal TrustedProposalIdentity LocalAuthority { get; }
        internal P13GenerationPublicationRuntime Runtime { get; }

        internal P13FreshGenerationPublication(
            P13FreshGenesisPublicationMaterial genesis,
            TrustedProposalIdentity localAuthority,
            P13GenerationPublicationRuntime runtime)
        {
            Genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }
    }

    internal sealed class P13FreshGenesisPublicationMaterial
    {
        internal FreshHostGenesisOrigin Origin { get; }
        internal FreshHostGenesisResult Result { get; }
        internal P13FreshHostGenesisClaimLease GenesisClaim { get; }

        internal P13FreshGenesisPublicationMaterial(
            FreshHostGenesisOrigin origin,
            FreshHostGenesisResult result,
            P13FreshHostGenesisClaimLease genesisClaim)
        {
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Result = result ?? throw new ArgumentNullException(nameof(result));
            GenesisClaim = genesisClaim
                ?? throw new ArgumentNullException(nameof(genesisClaim));
        }
    }

    internal sealed class P13ClientGenerationPublication
    {
        internal P13VerifiedClientGenerationMaterial Material { get; }
        internal TrustedProposalIdentity LocalAuthority { get; }
        internal P13GenerationPublicationRuntime Runtime { get; }

        internal P13ClientGenerationPublication(
            P13VerifiedClientGenerationMaterial material,
            TrustedProposalIdentity localAuthority,
            P13GenerationPublicationRuntime runtime)
        {
            Material = material ?? throw new ArgumentNullException(nameof(material));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }
    }

    public interface IP13FreshHostControlInputsFactory
    {
        P13CanonicalGenerationInputs Create(FreshHostGenesisResult result);
    }

    public sealed class P13FreshHostAssemblyRequest
    {
        public FreshHostGenesisOrigin Origin { get; }
        public PreGenerationNativeTickFacts NativeTickFacts { get; }
        public P13FreshHostGenesisClaimLease GenesisClaim { get; }
        public PreGenerationNativeTickFactsClaimLease NativeTickFactsClaim
            => GenesisClaim.NativeTickFactsClaim;
        public TrustedProposalIdentity LocalAuthority { get; }
        public IP13FreshHostControlInputsFactory ControlInputs { get; }
        public P13AuthenticatedControlBootstrap Bootstrap { get; }

        public P13FreshHostAssemblyRequest(
            FreshHostGenesisOrigin origin,
            P13FreshHostGenesisClaimLease genesisClaim,
            TrustedProposalIdentity localAuthority,
            IP13FreshHostControlInputsFactory controlInputs,
            P13AuthenticatedControlBootstrap bootstrap)
        {
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            GenesisClaim = genesisClaim
                ?? throw new ArgumentNullException(nameof(genesisClaim));
            NativeTickFacts = NativeTickFactsClaim.Facts;
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            ControlInputs = controlInputs
                ?? throw new ArgumentNullException(nameof(controlInputs));
            Bootstrap = bootstrap
                ?? throw new ArgumentNullException(nameof(bootstrap));
            if (!ReferenceEquals(GenesisClaim.Origin, Origin)
                || !ReferenceEquals(NativeTickFactsClaim.Facts, NativeTickFacts)
                || !ReferenceEquals(
                    NativeTickFacts.WorldCompletion,
                    Origin.NativeCompletion)
                || NativeTickFacts.CanonicalGeneration
                    != Origin.CanonicalGeneration
                || NativeTickFacts.CutTick != Origin.CutTick)
            {
                throw new ArgumentException(
                    "Fresh assembly requires one exact origin-bound native timing claim.",
                    nameof(genesisClaim));
            }
        }
    }

    public sealed class P13ClientAssemblyRequest
    {
        public P13ClientSnapshotAssemblyMaterial Material { get; }
        public P13CanonicalGenerationInputs ControlInputs { get; }
        public TrustedProposalIdentity LocalAuthority { get; }
        public P13AuthenticatedControlBootstrap Bootstrap { get; }

        public P13ClientAssemblyRequest(
            P13ClientSnapshotAssemblyMaterial material,
            P13CanonicalGenerationInputs controlInputs,
            TrustedProposalIdentity localAuthority,
            P13AuthenticatedControlBootstrap bootstrap)
        {
            Material = material ?? throw new ArgumentNullException(nameof(material));
            ControlInputs = controlInputs
                ?? throw new ArgumentNullException(nameof(controlInputs));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            Bootstrap = bootstrap
                ?? throw new ArgumentNullException(nameof(bootstrap));
            if (ControlInputs.CanonicalGeneration != Material.CanonicalGeneration)
                throw new ArgumentException(
                    "Client assembly control inputs target a different generation.");
        }
    }

    internal sealed class P13GenerationAssemblyFactories
    {
        internal ProductionGenerationSimulationFactory Simulations { get; }
        internal ProductionP13SessionControlFactory Controls { get; }
        internal IP13GenerationCommandPlaneFactory CommandPlanes { get; }

        internal P13GenerationAssemblyFactories(
            ProductionGenerationSimulationFactory simulations,
            ProductionP13SessionControlFactory controls,
            IP13GenerationCommandPlaneFactory commandPlanes)
        {
            Simulations = simulations ?? throw new ArgumentNullException(nameof(simulations));
            Controls = controls ?? throw new ArgumentNullException(nameof(controls));
            CommandPlanes = commandPlanes
                ?? throw new ArgumentNullException(nameof(commandPlanes));
        }
    }

    internal sealed class P13GenerationProcessSlots
    {
        internal GenerationSimulationLoopBindingSlot Loop { get; }
        internal P13SessionControlSlot Control { get; }
        internal P13GenerationSessionFactoriesSlot SessionFactories { get; }

        internal P13GenerationProcessSlots(
            GenerationSimulationLoopBindingSlot loop,
            P13SessionControlSlot control,
            P13GenerationSessionFactoriesSlot sessionFactories)
        {
            Loop = loop ?? throw new ArgumentNullException(nameof(loop));
            Control = control ?? throw new ArgumentNullException(nameof(control));
            SessionFactories = sessionFactories
                ?? throw new ArgumentNullException(nameof(sessionFactories));
        }
    }

    internal sealed class P13GenerationAssemblyServices
    {
        internal IP13GenerationPublicationPort Publication { get; }
        internal FreshHostGenesisBootstrapExecutor Genesis { get; }
        internal P13GenerationAssemblyGuards Guards { get; }
        internal IP13AuthenticatedClientPreloadSource Bootstraps { get; }

        internal P13GenerationAssemblyServices(
            IP13GenerationPublicationPort publication,
            FreshHostGenesisBootstrapExecutor genesis,
            P13GenerationAssemblyGuards guards,
            IP13AuthenticatedClientPreloadSource bootstraps)
        {
            Publication = publication
                ?? throw new ArgumentNullException(nameof(publication));
            Genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
            Guards = guards ?? throw new ArgumentNullException(nameof(guards));
            Bootstraps = bootstraps
                ?? throw new ArgumentNullException(nameof(bootstraps));
        }
    }

    internal sealed class P13GenerationAssemblyGuards
    {
        internal ICanonicalNativeLayoutPort NativeLayout { get; }
        internal P13SessionTerminationSlot Termination { get; }

        internal P13GenerationAssemblyGuards(
            ICanonicalNativeLayoutPort nativeLayout,
            P13SessionTerminationSlot termination)
        {
            NativeLayout = nativeLayout
                ?? throw new ArgumentNullException(nameof(nativeLayout));
            Termination = termination
                ?? throw new ArgumentNullException(nameof(termination));
        }
    }

    internal sealed class P13GenerationRollbackState
    {
        internal CanonicalEpochGeneration Generation { get; }
        internal P13GenerationRollbackRuntime Runtime { get; }
        internal P13GenerationInstallState Installed { get; }

        internal P13GenerationRollbackState(
            CanonicalEpochGeneration generation,
            P13GenerationRollbackRuntime runtime,
            P13GenerationInstallState installed)
        {
            Generation = generation;
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            Installed = installed ?? throw new ArgumentNullException(nameof(installed));
        }
    }

    internal sealed class P13GenerationRollbackRuntime
    {
        internal GenerationSimulationAggregate Simulation { get; }
        internal ProductionP13SessionControl Control { get; }
        internal P13GenerationCommandPlane CommandPlane { get; }
        internal P13AuthenticatedControlBootstrap Bootstrap { get; }
        internal P13ClientSnapshotActivation ClientActivation { get; }

        internal P13GenerationRollbackRuntime(
            GenerationSimulationAggregate simulation,
            ProductionP13SessionControl control,
            P13GenerationCommandPlane commandPlane,
            P13AuthenticatedControlBootstrap bootstrap,
            P13ClientSnapshotActivation clientActivation = null)
        {
            Simulation = simulation;
            Control = control;
            CommandPlane = commandPlane;
            Bootstrap = bootstrap;
            ClientActivation = clientActivation;
        }
    }

    internal sealed class P13GenerationInstallState
    {
        internal bool Control { get; }
        internal bool Factories { get; }

        internal P13GenerationInstallState(bool control, bool factories)
        {
            Control = control;
            Factories = factories;
        }
    }

}
