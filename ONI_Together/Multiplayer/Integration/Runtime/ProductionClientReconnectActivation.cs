using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Composition;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public interface IClientReconnectActivationInputs
    {
        bool TryRead(
            out AuthenticatedClientSessionProjection projection,
            out CanonicalSnapshot snapshot,
            out SnapshotLoadCoordinator loader,
            out ClientWorldLoadFence worldLoadFence,
            out IClientNativeWorldRebindProof nativeWorldProof,
            out IClientAppliedCheckpointStore checkpointStore,
            out IClientLiveRebindFactory runtimeFactory);
    }

    public interface IClientSessionRuntimePublication
    {
        void Publish(ClientSessionStart start, ClientSessionRuntime runtime);
    }

    public sealed class ProductionClientSessionRuntimePublicationSlot
        : IClientSessionRuntimePublication
    {
        private readonly object _gate = new object();
        private IClientSessionRuntimePublication _active;

        public void Bind(IClientSessionRuntimePublication publication)
        {
            if (publication == null)
                throw new ArgumentNullException(nameof(publication));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "Client session runtime publication is already bound.");
                _active = publication;
            }
        }

        public void Publish(ClientSessionStart start, ClientSessionRuntime runtime)
        {
            IClientSessionRuntimePublication active;
            lock (_gate) active = _active;
            if (active == null)
                throw new InvalidOperationException(
                    "Client session runtime publication is not bound.");
            active.Publish(start, runtime);
        }
    }

    public interface IClientReconnectActivation
    {
        bool TryActivate();
        void Close();
    }

    public interface IClientReconnectActivationInputsFactory
    {
        IClientReconnectActivationInputs Create(
            AuthenticatedClientSessionProjectionSlot projections,
            IClientLiveRebindFactory runtimeFactory);
    }

    public sealed class ProductionClientReconnectActivation
        : IClientReconnectActivation
    {
        private readonly object _gate = new object();
        private readonly IClientReconnectActivationInputs _inputs;
        private readonly IClientSessionRuntimePublication _publication;
        private bool _activated;
        private bool _closed;

        public ProductionClientReconnectActivation(
            IClientReconnectActivationInputs inputs,
            IClientSessionRuntimePublication publication)
        {
            _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            _publication = publication
                ?? throw new ArgumentNullException(nameof(publication));
        }

        public bool TryActivate()
        {
            lock (_gate)
            {
                if (_closed)
                    return false;
                if (_activated)
                    return true;
                if (!_inputs.TryRead(
                    out AuthenticatedClientSessionProjection projection,
                    out CanonicalSnapshot snapshot,
                    out SnapshotLoadCoordinator loader,
                    out ClientWorldLoadFence worldLoadFence,
                    out IClientNativeWorldRebindProof nativeWorldProof,
                    out IClientAppliedCheckpointStore checkpointStore,
                    out IClientLiveRebindFactory runtimeFactory))
                    return false;
                if (projection == null
                    || projection.Admission.Mode != AdmissionMode.Reconnect)
                    return false;
                ClientSessionStart start = projection.CreateReconnectRebindStart(
                    snapshot,
                    loader,
                    worldLoadFence,
                    nativeWorldProof,
                    checkpointStore);
                ClientSessionRuntime runtime = runtimeFactory.CreateLiveRebind(start);
                try
                {
                    _publication.Publish(start, runtime);
                    _activated = true;
                    return true;
                }
                catch
                {
                    runtime.Terminate("Client reconnect publication failed.");
                    throw;
                }
            }
        }

        public void Close()
        {
            lock (_gate)
                _closed = true;
        }
    }

    public sealed class ProductionClientReconnectActivationSlot
        : IClientReconnectActivation
    {
        private readonly object _gate = new object();
        private IClientReconnectActivation _active;

        public void Bind(IClientReconnectActivation activation)
        {
            if (activation == null)
                throw new ArgumentNullException(nameof(activation));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "Client reconnect activation is already bound.");
                _active = activation;
            }
        }

        public bool TryActivate()
        {
            IClientReconnectActivation active;
            lock (_gate) active = _active;
            lock (_gate)
            {
                if (!ReferenceEquals(_active, active))
                    return false;
                return active != null && active.TryActivate();
            }
        }

        public void Close()
        {
            IClientReconnectActivation active;
            lock (_gate) active = _active;
            lock (_gate)
            {
                if (!ReferenceEquals(_active, active))
                    return;
                active?.Close();
            }
        }

        internal void ClearExact(IClientReconnectActivation activation)
        {
            if (activation == null)
                throw new ArgumentNullException(nameof(activation));
            lock (_gate)
            {
                if (!ReferenceEquals(_active, activation))
                    throw new InvalidOperationException(
                        "Only the exact generation reconnect activation may clear.");
                _active = null;
            }
        }
    }

    public sealed class ProductionClientReconnectActivationInputSlot
        : IClientReconnectActivationInputs
    {
        private readonly object _gate = new object();
        private IClientReconnectActivationInputs _active;

        public void Bind(IClientReconnectActivationInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "Client reconnect activation inputs are already bound.");
                _active = inputs;
            }
        }

        public bool TryRead(
            out AuthenticatedClientSessionProjection projection,
            out CanonicalSnapshot snapshot,
            out SnapshotLoadCoordinator loader,
            out ClientWorldLoadFence worldLoadFence,
            out IClientNativeWorldRebindProof nativeWorldProof,
            out IClientAppliedCheckpointStore checkpointStore,
            out IClientLiveRebindFactory runtimeFactory)
        {
            IClientReconnectActivationInputs active;
            lock (_gate) active = _active;
            if (active == null)
            {
                projection = null;
                snapshot = null;
                loader = null;
                worldLoadFence = null;
                nativeWorldProof = null;
                checkpointStore = null;
                runtimeFactory = null;
                return false;
            }
            return active.TryRead(
                out projection,
                out snapshot,
                out loader,
                out worldLoadFence,
                out nativeWorldProof,
                out checkpointStore,
                out runtimeFactory);
        }
    }

    public sealed class ProductionClientReconnectActivationInputsFactory
        : IClientReconnectActivationInputsFactory
    {
        private readonly SealedArtifactLifecycle _artifacts;
        private readonly IProductionNativeRuntime _nativeRuntime;
        private readonly LifecycleRegistry _lifecycles;
        private readonly ICanonicalDeterministicStatePort _deterministicState;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;
        private readonly IClientNativeWorldRebindProof _nativeWorldProof;
        private readonly IClientAppliedCheckpointStore _checkpointStore;
        private readonly WorldLoadLifecycleStateMachine _worldLoadLifecycle;

        public ProductionClientReconnectActivationInputsFactory(
            SealedArtifactLifecycle artifacts,
            IProductionNativeRuntime nativeRuntime,
            LifecycleRegistry lifecycles,
            ICanonicalDeterministicStatePort deterministicState,
            SyncRegistry executions,
            ProposalRegistry proposals,
            IClientNativeWorldRebindProof nativeWorldProof,
            IClientAppliedCheckpointStore checkpointStore,
            WorldLoadLifecycleStateMachine worldLoadLifecycle)
        {
            _artifacts = artifacts
                ?? throw new ArgumentNullException(nameof(artifacts));
            _nativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _deterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
            _executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            _proposals = proposals
                ?? throw new ArgumentNullException(nameof(proposals));
            _nativeWorldProof = nativeWorldProof
                ?? throw new ArgumentNullException(nameof(nativeWorldProof));
            _checkpointStore = checkpointStore
                ?? throw new ArgumentNullException(nameof(checkpointStore));
            _worldLoadLifecycle = worldLoadLifecycle
                ?? throw new ArgumentNullException(nameof(worldLoadLifecycle));
        }

        public IClientReconnectActivationInputs Create(
            AuthenticatedClientSessionProjectionSlot projections,
            IClientLiveRebindFactory runtimeFactory)
        {
            return new ProductionClientReconnectActivationInputs(
                projections,
                _artifacts,
                _nativeRuntime,
                _lifecycles,
                _deterministicState,
                _executions,
                _proposals,
                _nativeWorldProof,
                _checkpointStore,
                runtimeFactory,
                _worldLoadLifecycle);
        }
    }

    public sealed class ProductionClientReconnectActivationInputs
        : IClientReconnectActivationInputs
    {
        private readonly AuthenticatedClientSessionProjectionSlot _projections;
        private readonly SealedArtifactLifecycle _artifacts;
        private readonly ProductionClientSnapshotLoaderInputs _loaderInputs;
        private readonly IClientNativeWorldRebindProof _nativeWorldProof;
        private readonly IClientAppliedCheckpointStore _checkpointStore;
        private readonly IClientLiveRebindFactory _runtimeFactory;
        private readonly WorldLoadLifecycleStateMachine _worldLoadLifecycle;

        public ProductionClientReconnectActivationInputs(
            AuthenticatedClientSessionProjectionSlot projections,
            SealedArtifactLifecycle artifacts,
            IProductionNativeRuntime nativeRuntime,
            LifecycleRegistry lifecycles,
            ICanonicalDeterministicStatePort deterministicState,
            SyncRegistry executions,
            ProposalRegistry proposals,
            IClientNativeWorldRebindProof nativeWorldProof,
            IClientAppliedCheckpointStore checkpointStore,
            IClientLiveRebindFactory runtimeFactory,
            WorldLoadLifecycleStateMachine worldLoadLifecycle)
        {
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
            _artifacts = artifacts
                ?? throw new ArgumentNullException(nameof(artifacts));
            _loaderInputs = new ProductionClientSnapshotLoaderInputs(
                new ProductionClientSnapshotStatePorts(
                    nativeRuntime,
                    deterministicState,
                    lifecycles),
                new ProductionFrozenRegistries(executions, proposals));
            _nativeWorldProof = nativeWorldProof
                ?? throw new ArgumentNullException(nameof(nativeWorldProof));
            _checkpointStore = checkpointStore
                ?? throw new ArgumentNullException(nameof(checkpointStore));
            _runtimeFactory = runtimeFactory
                ?? throw new ArgumentNullException(nameof(runtimeFactory));
            _worldLoadLifecycle = worldLoadLifecycle
                ?? throw new ArgumentNullException(nameof(worldLoadLifecycle));
        }

        public bool TryRead(
            out AuthenticatedClientSessionProjection projection,
            out CanonicalSnapshot snapshot,
            out SnapshotLoadCoordinator loader,
            out ClientWorldLoadFence worldLoadFence,
            out IClientNativeWorldRebindProof nativeWorldProof,
            out IClientAppliedCheckpointStore checkpointStore,
            out IClientLiveRebindFactory runtimeFactory)
        {
            projection = null;
            snapshot = null;
            loader = null;
            worldLoadFence = null;
            nativeWorldProof = null;
            checkpointStore = null;
            runtimeFactory = null;
            if (!_projections.TryCapture(out projection)
                || projection.Admission.Mode != AdmissionMode.Reconnect
                || !_artifacts.TryReadPublished(
                    out SealedCanonicalArtifact artifact)
                || !artifact.IsCurrent())
            {
                projection = null;
                return false;
            }
            snapshot = artifact.Snapshot;
            loader = ProductionClientSnapshotLoaderFactory.Create(_loaderInputs);
            worldLoadFence = new ClientWorldLoadFence(
                _worldLoadLifecycle);
            nativeWorldProof = _nativeWorldProof;
            checkpointStore = _checkpointStore;
            runtimeFactory = _runtimeFactory;
            return true;
        }
    }
}
