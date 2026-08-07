using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal interface IGenerationPublicationReservation : IDisposable
    {
        void Commit();
    }

    internal interface IGenerationPublicationPort
    {
        IGenerationPublicationReservation PrepareFreshHost(
            FreshGenerationPublication publication);

        IGenerationPublicationReservation PrepareClient(
            ClientGenerationPublication publication);

        void ClearExact(CanonicalEpochGeneration generation);
    }

    public interface IClientSnapshotActivationFactory
    {
        ClientSnapshotActivation Create(
            ClientSnapshotAssemblyMaterial material,
            GenerationSimulationAggregate simulation);
    }

    public sealed class ClientSnapshotActivation
    {
        public ClientSessionStart Start { get; }
        public VerifiedClientGenerationMaterial VerifiedMaterial { get; }
        public SnapshotLoadCoordinator Loader => Start.Epoch.Loader;
        public ClientWorldLoadFence WorldLoadFence => Start.Epoch.WorldLoadFence;
        private readonly System.Action _clear;

        private ClientSnapshotActivation(
            ClientSessionStart start)
        {
            Start = start ?? throw new ArgumentNullException(nameof(start));
            VerifiedMaterial = new VerifiedClientGenerationMaterial(start);
        }

        internal ClientSnapshotActivation(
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

    internal sealed class GenerationPublicationRuntime
    {
        internal ProductionSessionControl Control { get; }
        internal GenerationSimulationAggregate Simulation { get; }
        internal NativeLayoutManifest NativeLayout { get; }

        internal GenerationPublicationRuntime(
            ProductionSessionControl control,
            GenerationSimulationAggregate simulation,
            NativeLayoutManifest nativeLayout)
        {
            Control = control ?? throw new ArgumentNullException(nameof(control));
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
            NativeLayout = nativeLayout
                ?? throw new ArgumentNullException(nameof(nativeLayout));
        }
    }

    internal sealed class FreshGenerationPublication
    {
        internal FreshGenesisPublicationMaterial Genesis { get; }
        internal TrustedProposalIdentity LocalAuthority { get; }
        internal GenerationPublicationRuntime Runtime { get; }

        internal FreshGenerationPublication(
            FreshGenesisPublicationMaterial genesis,
            TrustedProposalIdentity localAuthority,
            GenerationPublicationRuntime runtime)
        {
            Genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }
    }

    internal sealed class FreshGenesisPublicationMaterial
    {
        internal FreshHostGenesisOrigin Origin { get; }
        internal FreshHostGenesisResult Result { get; }
        internal FreshHostGenesisClaimLease GenesisClaim { get; }

        internal FreshGenesisPublicationMaterial(
            FreshHostGenesisOrigin origin,
            FreshHostGenesisResult result,
            FreshHostGenesisClaimLease genesisClaim)
        {
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Result = result ?? throw new ArgumentNullException(nameof(result));
            GenesisClaim = genesisClaim
                ?? throw new ArgumentNullException(nameof(genesisClaim));
        }
    }

    internal sealed class ClientGenerationPublication
    {
        internal VerifiedClientGenerationMaterial Material { get; }
        internal TrustedProposalIdentity LocalAuthority { get; }
        internal GenerationPublicationRuntime Runtime { get; }

        internal ClientGenerationPublication(
            VerifiedClientGenerationMaterial material,
            TrustedProposalIdentity localAuthority,
            GenerationPublicationRuntime runtime)
        {
            Material = material ?? throw new ArgumentNullException(nameof(material));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }
    }

    public interface IFreshHostControlInputsFactory
    {
        CanonicalGenerationInputs Create(FreshHostGenesisResult result);
    }

    public sealed class FreshHostAssemblyRequest
    {
        public FreshHostGenesisOrigin Origin { get; }
        public PreGenerationNativeTickFacts NativeTickFacts { get; }
        public FreshHostGenesisClaimLease GenesisClaim { get; }
        public PreGenerationNativeTickFactsClaimLease NativeTickFactsClaim
            => GenesisClaim.NativeTickFactsClaim;
        public TrustedProposalIdentity LocalAuthority { get; }
        public IFreshHostControlInputsFactory ControlInputs { get; }
        public AuthenticatedControlBootstrap Bootstrap { get; }

        public FreshHostAssemblyRequest(
            FreshHostGenesisOrigin origin,
            FreshHostGenesisClaimLease genesisClaim,
            TrustedProposalIdentity localAuthority,
            IFreshHostControlInputsFactory controlInputs,
            AuthenticatedControlBootstrap bootstrap)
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

    public sealed class ClientAssemblyRequest
    {
        public ClientSnapshotAssemblyMaterial Material { get; }
        public CanonicalGenerationInputs ControlInputs { get; }
        public TrustedProposalIdentity LocalAuthority { get; }
        public AuthenticatedControlBootstrap Bootstrap { get; }

        public ClientAssemblyRequest(
            ClientSnapshotAssemblyMaterial material,
            CanonicalGenerationInputs controlInputs,
            TrustedProposalIdentity localAuthority,
            AuthenticatedControlBootstrap bootstrap)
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

    internal sealed class GenerationAssemblyFactories
    {
        internal ProductionGenerationSimulationFactory Simulations { get; }
        internal ProductionSessionControlFactory Controls { get; }
        internal IGenerationCommandPlaneFactory CommandPlanes { get; }

        internal GenerationAssemblyFactories(
            ProductionGenerationSimulationFactory simulations,
            ProductionSessionControlFactory controls,
            IGenerationCommandPlaneFactory commandPlanes)
        {
            Simulations = simulations ?? throw new ArgumentNullException(nameof(simulations));
            Controls = controls ?? throw new ArgumentNullException(nameof(controls));
            CommandPlanes = commandPlanes
                ?? throw new ArgumentNullException(nameof(commandPlanes));
        }
    }

    internal sealed class GenerationProcessSlots
    {
        internal GenerationSimulationLoopBindingSlot Loop { get; }
        internal SessionControlSlot Control { get; }
        internal GenerationSessionFactoriesSlot SessionFactories { get; }

        internal GenerationProcessSlots(
            GenerationSimulationLoopBindingSlot loop,
            SessionControlSlot control,
            GenerationSessionFactoriesSlot sessionFactories)
        {
            Loop = loop ?? throw new ArgumentNullException(nameof(loop));
            Control = control ?? throw new ArgumentNullException(nameof(control));
            SessionFactories = sessionFactories
                ?? throw new ArgumentNullException(nameof(sessionFactories));
        }
    }

    internal sealed class GenerationAssemblyServices
    {
        internal IGenerationPublicationPort Publication { get; }
        internal FreshHostGenesisBootstrapExecutor Genesis { get; }
        internal GenerationAssemblyGuards Guards { get; }
        internal IAuthenticatedClientPreloadSource Bootstraps { get; }

        internal GenerationAssemblyServices(
            IGenerationPublicationPort publication,
            FreshHostGenesisBootstrapExecutor genesis,
            GenerationAssemblyGuards guards,
            IAuthenticatedClientPreloadSource bootstraps)
        {
            Publication = publication
                ?? throw new ArgumentNullException(nameof(publication));
            Genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
            Guards = guards ?? throw new ArgumentNullException(nameof(guards));
            Bootstraps = bootstraps
                ?? throw new ArgumentNullException(nameof(bootstraps));
        }
    }

    internal sealed class GenerationAssemblyGuards
    {
        internal ICanonicalNativeLayoutPort NativeLayout { get; }
        internal SessionTerminationSlot Termination { get; }

        internal GenerationAssemblyGuards(
            ICanonicalNativeLayoutPort nativeLayout,
            SessionTerminationSlot termination)
        {
            NativeLayout = nativeLayout
                ?? throw new ArgumentNullException(nameof(nativeLayout));
            Termination = termination
                ?? throw new ArgumentNullException(nameof(termination));
        }
    }

    internal sealed class GenerationRollbackState
    {
        internal CanonicalEpochGeneration Generation { get; }
        internal GenerationRollbackRuntime Runtime { get; }
        internal GenerationInstallState Installed { get; }

        internal GenerationRollbackState(
            CanonicalEpochGeneration generation,
            GenerationRollbackRuntime runtime,
            GenerationInstallState installed)
        {
            Generation = generation;
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            Installed = installed ?? throw new ArgumentNullException(nameof(installed));
        }
    }

    internal sealed class GenerationRollbackRuntime
    {
        internal GenerationSimulationAggregate Simulation { get; }
        internal ProductionSessionControl Control { get; }
        internal GenerationCommandPlane CommandPlane { get; }
        internal AuthenticatedControlBootstrap Bootstrap { get; }
        internal ClientSnapshotActivation ClientActivation { get; }

        internal GenerationRollbackRuntime(
            GenerationSimulationAggregate simulation,
            ProductionSessionControl control,
            GenerationCommandPlane commandPlane,
            AuthenticatedControlBootstrap bootstrap,
            ClientSnapshotActivation clientActivation = null)
        {
            Simulation = simulation;
            Control = control;
            CommandPlane = commandPlane;
            Bootstrap = bootstrap;
            ClientActivation = clientActivation;
        }
    }

    internal sealed class GenerationInstallState
    {
        internal bool Control { get; }
        internal bool Factories { get; }

        internal GenerationInstallState(bool control, bool factories)
        {
            Control = control;
            Factories = factories;
        }
    }

}
