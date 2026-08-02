using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal interface IP13GenerationCommandPlaneFactory
    {
        P13GenerationCommandPlane Create(
            P13AuthenticatedControlBootstrap bootstrap,
            P13CanonicalGenerationInputs inputs,
            GenerationSimulationAggregate simulation);
    }

    internal sealed class P13GenerationSessionFactories
    {
        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal IHostAuthoritySessionFactory Host { get; }
        internal IClientLiveRebindFactory Client { get; }
        internal ISimulationLoopSink Simulation { get; }

        internal P13GenerationSessionFactories(
            CanonicalEpochGeneration generation,
            P13GenerationSessionFactoryPorts ports)
        {
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            Host = ports.Host;
            Client = ports.Client;
            Simulation = ports.Simulation;
        }
    }

    internal sealed class P13GenerationSessionFactoryPorts
    {
        internal IHostAuthoritySessionFactory Host { get; }
        internal IClientLiveRebindFactory Client { get; }
        internal ISimulationLoopSink Simulation { get; }

        internal P13GenerationSessionFactoryPorts(
            IHostAuthoritySessionFactory host,
            IClientLiveRebindFactory client,
            ISimulationLoopSink simulation)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
        }
    }

    public sealed class P13GenerationSessionFactoriesSlot
        : IHostAuthoritySessionFactory,
          IClientSessionRuntimeFactory
    {
        private readonly object _gate = new object();
        private P13GenerationSessionFactories _active;

        internal void Install(P13GenerationSessionFactories factories)
        {
            if (factories == null) throw new ArgumentNullException(nameof(factories));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "Generation session factories are already installed.");
                _active = factories;
            }
        }

        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_active == null || _active.CanonicalGeneration != generation)
                    throw new InvalidOperationException(
                        "Only the exact generation session factories may clear.");
                _active = null;
            }
        }

        public HostAuthorityCoordinator Create(HostAuthoritySeed seed)
        {
            lock (_gate) return Require().Host.Create(seed);
        }

        ClientSessionRuntime IClientSessionRuntimeFactory.Create(
            ClientSessionStart start)
        {
            lock (_gate) return Require().Client.Create(start);
        }

        private P13GenerationSessionFactories Require()
            => _active ?? throw new InvalidOperationException(
                "No P13 generation session factories are installed.");
    }

    public interface IInitialHostArtifactCapturePort
    {
        P13SealedCanonicalArtifact CaptureAndPublishInitialArtifact(
            CanonicalSnapshotCaptureRequest request,
            SnapshotGeneration snapshotGeneration);
    }

    public sealed class P13HostAuthoritySeedSource : IHostAuthoritySeedSource
    {
        private readonly P13SealedArtifactLifecycle _artifacts;
        private readonly IHostAuthoritySeedProjectionSource _projections;
        private readonly IHostAuthorityLifecycleBindingProjection _lifecycleBindings;

        public P13HostAuthoritySeedSource(
            P13SealedArtifactLifecycle artifacts,
            IHostAuthoritySeedProjectionSource projections,
            IHostAuthorityLifecycleBindingProjection lifecycleBindings)
        {
            _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
            _lifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
        }

        public bool TryReadPersistedSeed(
            out HostAuthoritySeed seed,
            out IP13ArtifactCurrentness currentness)
        {
            if (!TryReadSeed(out seed, out currentness))
                return false;
            try
            {
                _lifecycleBindings.Require(seed.Position.CanonicalGeneration);
                return currentness.IsCurrent;
            }
            catch (InvalidOperationException)
            {
                seed = null;
                currentness = null;
                return false;
            }
        }

        private bool TryReadSeed(
            out HostAuthoritySeed seed,
            out IP13ArtifactCurrentness currentness)
        {
            seed = null;
            currentness = null;
            if (!_artifacts.TryReadPublished(out P13SealedCanonicalArtifact artifact))
                return false;
            try
            {
                HostAuthoritySeedProjection projection = _projections
                    .CaptureSeedProjection(artifact.Snapshot);
                if (projection == null
                    || !ReferenceEquals(projection.Snapshot, artifact.Snapshot))
                    return false;
                seed = projection.CreateSeed();
                currentness = new P13ArtifactCurrentness(artifact);
                return currentness.IsCurrent;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    public sealed class P13ClientSessionStartSource : IClientSessionPreloadSource
    {
        private readonly P13SealedArtifactLifecycle _artifacts;
        private readonly IAuthenticatedClientSessionProjectionSource _projections;

        public P13ClientSessionStartSource(
            P13SealedArtifactLifecycle artifacts,
            IAuthenticatedClientSessionProjectionSource projections)
        {
            _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
        }

        public bool TryReadAuthenticatedPreload(
            out AuthenticatedClientSessionPreload preload,
            out IP13ArtifactCurrentness currentness)
        {
            preload = null;
            currentness = null;
            if (!_artifacts.TryReadPublished(out P13SealedCanonicalArtifact artifact))
                return false;
            AuthenticatedClientSessionProjection projection;
            try
            {
                projection = _projections.Capture();
                if (projection == null)
                    return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            if (projection.Admission.Mode != P13AdmissionMode.Fresh)
                throw new InvalidOperationException(
                    "Reconnect admission requires a native-world rebind port.");
            try
            {
                preload = projection.CreatePreload(
                    artifact.Snapshot,
                    artifact.SnapshotGeneration);
                currentness = new P13ArtifactCurrentness(artifact);
                return currentness.IsCurrent;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
