using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Client
{
    public sealed class ClientSessionCatalogs
    {
        public SyncRegistry Execution { get; }
        public ProposalRegistry Proposals { get; }
        public ClientAuthorityCodecSet AuthorityCodecs { get; }
        public ReadyCommittedMessageCodec ReadyCommitted { get; }

        public ClientSessionCatalogs(
            SyncRegistry execution,
            ProposalRegistry proposals,
            ClientAuthorityCodecSet authorityCodecs,
            ReadyCommittedMessageCodec readyCommitted)
        {
            Execution = execution ?? throw new ArgumentNullException(nameof(execution));
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            AuthorityCodecs = authorityCodecs
                ?? throw new ArgumentNullException(nameof(authorityCodecs));
            ReadyCommitted = readyCommitted
                ?? throw new ArgumentNullException(nameof(readyCommitted));
        }
    }

    public sealed class ClientSessionPorts
    {
        public IClientStateHashPortFactory StateHashFactory { get; }
        public ISessionRandomStatePort CommandRandomState { get; }
        public IZeroCommandTickRandomPort ZeroCommandRandom { get; }
        public IClientAppliedCheckpointStore CheckpointStore { get; }
        public IClientNativeWorldRebindPort NativeWorldRebind { get; }

        /// <summary>
        /// Carries the client's acknowledgement of the Ready handoff back to
        /// the host, which is what lets the host commit it.
        /// </summary>
        public IClientReadyTransportPort ReadyTransport { get; }
        public ReadyPreparedAckCodec ReadyAckCodec { get; }
        public IClientLocalWorldResumePort LocalWorldResume { get; }

        public ClientSessionPorts(
            IClientStateHashPortFactory stateHashFactory,
            ISessionRandomStatePort commandRandomState,
            IZeroCommandTickRandomPort zeroCommandRandom,
            IClientAppliedCheckpointStore checkpointStore,
            IClientNativeWorldRebindPort nativeWorldRebind,
            IClientReadyTransportPort readyTransport,
            ReadyPreparedAckCodec readyAckCodec,
            IClientLocalWorldResumePort localWorldResume)
        {
            ReadyTransport = readyTransport
                ?? throw new ArgumentNullException(nameof(readyTransport));
            ReadyAckCodec = readyAckCodec
                ?? throw new ArgumentNullException(nameof(readyAckCodec));
            LocalWorldResume = localWorldResume
                ?? throw new ArgumentNullException(nameof(localWorldResume));
            StateHashFactory = stateHashFactory
                ?? throw new ArgumentNullException(nameof(stateHashFactory));
            CommandRandomState = commandRandomState
                ?? throw new ArgumentNullException(nameof(commandRandomState));
            ZeroCommandRandom = zeroCommandRandom
                ?? throw new ArgumentNullException(nameof(zeroCommandRandom));
            CheckpointStore = checkpointStore
                ?? throw new ArgumentNullException(nameof(checkpointStore));
            NativeWorldRebind = nativeWorldRebind
                ?? throw new ArgumentNullException(nameof(nativeWorldRebind));
        }
    }

    public sealed class ClientSessionCapacities
    {
        public int Commands { get; }
        public int JournalFrames { get; }
        public int PendingTicks { get; }

        public ClientSessionCapacities(
            int commands,
            int journalFrames,
            int pendingTicks)
        {
            if (commands <= 0)
                throw new ArgumentOutOfRangeException(nameof(commands));
            if (journalFrames <= 0)
                throw new ArgumentOutOfRangeException(nameof(journalFrames));
            if (pendingTicks <= 0)
                throw new ArgumentOutOfRangeException(nameof(pendingTicks));
            Commands = commands;
            JournalFrames = journalFrames;
            PendingTicks = pendingTicks;
        }
    }

    public sealed class ClientEpochStart
    {
        public ClientEpochLease Lease { get; }
        public CanonicalSnapshot Snapshot { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public SnapshotLoadCoordinator Loader { get; }
        public ClientWorldLoadFence WorldLoadFence { get; }

        public ClientEpochStart(
            ClientEpochLease lease,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            SnapshotLoadCoordinator loader,
            ClientWorldLoadFence worldLoadFence)
        {
            Lease = lease ?? throw new ArgumentNullException(nameof(lease));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            SnapshotGeneration = snapshotGeneration;
            Loader = loader ?? throw new ArgumentNullException(nameof(loader));
            WorldLoadFence = worldLoadFence
                ?? throw new ArgumentNullException(nameof(worldLoadFence));
        }
    }

    public sealed class ClientSimulationStart
    {
        public ClientAppliedCheckpoint InitialCheckpoint { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public ClientSessionCapacities Capacities { get; }

        public ClientSimulationStart(
            ClientAppliedCheckpoint initialCheckpoint,
            JournalPrefixCommitment tailReplayTarget,
            ClientSessionCapacities capacities)
        {
            InitialCheckpoint = initialCheckpoint
                ?? throw new ArgumentNullException(nameof(initialCheckpoint));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            Capacities = capacities
                ?? throw new ArgumentNullException(nameof(capacities));
            ValidateTailReplayTarget(
                InitialCheckpoint.ReceivedCommitment,
                TailReplayTarget);
        }

        private static void ValidateTailReplayTarget(
            JournalPrefixCommitment initial,
            JournalPrefixCommitment target)
        {
            if (target.CanonicalGeneration != initial.CanonicalGeneration
                || target.FrameOrdinal < initial.FrameOrdinal
                || target.LastPublishedCommandSequence
                    < initial.LastPublishedCommandSequence
                || (target.FrameOrdinal == initial.FrameOrdinal
                    && !CommitmentsEqual(target, initial)))
            {
                throw new ArgumentException(
                    "Tail replay target does not extend the initial journal commitment.",
                    nameof(target));
            }
        }

        private static bool CommitmentsEqual(
            JournalPrefixCommitment left,
            JournalPrefixCommitment right)
        {
            return left != null
                && right != null
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.LastPublishedCommandSequence
                    == right.LastPublishedCommandSequence
                && left.PrefixDigest.Equals(right.PrefixDigest);
        }
    }

    public sealed class ClientSessionStart
    {
        public ClientEpochStart Epoch { get; }
        public ClientSimulationStart Simulation { get; }
        public JournalPrefixCommitment TailReplayTarget
            => Simulation.TailReplayTarget;
        public ReadyCommitToken ExpectedReadyToken { get; }
        public ClientRestorePlan RestorePlan { get; }

        public ClientSessionStart(
            ClientEpochStart epoch,
            ClientSimulationStart simulation,
            ReadyCommitToken expectedReadyToken,
            ClientRestorePlan restorePlan)
        {
            Epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
            ExpectedReadyToken = expectedReadyToken
                ?? throw new ArgumentNullException(nameof(expectedReadyToken));
            RestorePlan = restorePlan
                ?? throw new ArgumentNullException(nameof(restorePlan));
        }

        internal ClientSessionStart WithCheckpoint(
            ClientAppliedCheckpoint checkpoint,
            ClientRestorePlan restorePlan)
        {
            return new ClientSessionStart(
                Epoch,
                new ClientSimulationStart(
                    checkpoint ?? throw new ArgumentNullException(nameof(checkpoint)),
                    restorePlan.TailReplayTarget,
                    Simulation.Capacities),
                ExpectedReadyToken,
                restorePlan ?? throw new ArgumentNullException(nameof(restorePlan)));
        }
    }

    public interface IClientSessionRuntimeFactory
    {
        ClientSessionRuntime Create(ClientSessionStart start);
    }

    public interface IClientLiveRebindFactory : IClientSessionRuntimeFactory
    {
        ClientSessionRuntime CreateLiveRebind(ClientSessionStart start);
    }

    public sealed class ClientSessionRuntimeFactory
        : IClientSessionRuntimeFactory, IClientLiveRebindFactory
    {
        private readonly ClientSessionCatalogs _catalogs;
        private readonly ClientSessionPorts _ports;
        private readonly ClientTailBuffer _tailBuffer;
        private readonly ClientJournalBacklogSlot _journalBacklog;
        private readonly IGenerationNativeStepPlanPort _nativeStepPlans;

        public ClientSessionRuntimeFactory(
            ClientSessionCatalogs catalogs,
            ClientSessionPorts ports,
            ClientTailBuffer tailBuffer,
            ClientJournalBacklogSlot journalBacklog,
            IGenerationNativeStepPlanPort nativeStepPlans)
        {
            _catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
            _tailBuffer = tailBuffer
                ?? throw new ArgumentNullException(nameof(tailBuffer));
            _journalBacklog = journalBacklog
                ?? throw new ArgumentNullException(nameof(journalBacklog));
            _nativeStepPlans = nativeStepPlans
                ?? throw new ArgumentNullException(nameof(nativeStepPlans));
        }

        public ClientSessionRuntime Create(ClientSessionStart start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            return new ClientRestorePlanExecutor().Execute(
                start.RestorePlan,
                start,
                this,
                _ports.CheckpointStore);
        }

        public ClientSessionRuntime CreateColdStart(ClientSessionStart start)
        {
            if (start == null)
                throw new ArgumentNullException(nameof(start));
            if (start.RestorePlan.ExecutionKind
                != ClientRestoreExecutionKind.ColdNativeSnapshot)
                throw new InvalidOperationException(
                    "Cold-start factory received a non-cold restore plan.");
            ValidateCatalogs(start.Epoch.Lease);
            var epoch = new ClientEpochTransaction();
            ClientStepResult prepared = epoch.Prepare(
                start.Epoch.Lease,
                start.Epoch.Snapshot);
            if (prepared.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    "Client epoch snapshot load could not be prepared.");
            ClientEpochBinding binding = epoch.Binding;
            ValidateInitialCheckpoint(
                binding,
                start.Simulation.InitialCheckpoint,
                start.TailReplayTarget);
            ClientSessionRuntime runtime = CreateRuntime(start, epoch, binding);
            runtime.StartNativeLoad();
            return runtime;
        }

        private ClientSessionRuntime CreateRuntime(
            ClientSessionStart start,
            ClientEpochTransaction epoch,
            ClientEpochBinding binding)
        {
            JournalPrefixCommitment expectedJournalEnd =
                start.Simulation.InitialCheckpoint.ReceivedCommitment;
            var commands = new ScheduledCommandBuffer(
                binding.CanonicalGeneration,
                start.Simulation.Capacities.Commands,
                start.Simulation.InitialCheckpoint.AppliedReceipt);
            var stateGate = new ClientSessionStateGate();
            var cursor = new JournalReceiveCursor(
                start.Simulation.InitialCheckpoint.PendingJournalTail.BaseCommitment,
                commands,
                start.Simulation.Capacities.JournalFrames,
                stateGate);
            var receiver = new AuthorityFrameReceiver(binding, cursor, stateGate);
            var applyCursor = new SimulationApplyCursor(
                start.Simulation.InitialCheckpoint.AppliedReceipt);
            var pending = new ClientPendingTickLedger(
                start.Simulation.Capacities.PendingTicks);
            IClientStateHashPort stateHash = _ports.StateHashFactory.Create(binding)
                ?? throw new InvalidOperationException(
                    "Client state-hash factory returned no epoch-bound port.");
            var decoder = new AuthorityFrameDecoder(
                _catalogs.AuthorityCodecs,
                _catalogs.Execution);
            var journal = new ClientJournalCheckpointSource(
                stateGate,
                cursor,
                decoder,
                _catalogs.AuthorityCodecs.Envelope);
            ClientStepResult restored = journal.RestoreExact(
                start.Simulation.InitialCheckpoint.PendingJournalTail);
            if (restored == null || restored.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    restored?.Detail
                    ?? "Initial client checkpoint journal restore returned no result.");
            if (!JournalReceiveCursor.CommitmentsEqual(
                    journal.CurrentCommitment, expectedJournalEnd))
                throw new InvalidOperationException(
                    "Initial client checkpoint journal restore ended at the wrong frontier.");
            var checkpointCoordinator = new ClientAppliedCheckpointCoordinator(
                stateGate,
                applyCursor,
                pending,
                commands,
                journal,
                _ports.CheckpointStore,
                start.Simulation.InitialCheckpoint);
            var simulatorRuntime = new ClientSimulatorRuntime(
                applyCursor,
                pending,
                stateHash,
                _ports.ZeroCommandRandom,
                _nativeStepPlans);
            var simulator = new ClientSimulatorEngine(
                commands,
                new ClientCommandExecutor(
                    _catalogs.Execution,
                    _ports.CommandRandomState),
                simulatorRuntime,
                checkpointCoordinator,
                stateGate);
            var ingress = new ClientAuthorityIngress(decoder, receiver);
            var plane = new ClientCommandPlane(ingress, simulator, stateGate);
            var tail = new ClientTailReplayer(
                epoch,
                binding,
                new ClientTailReplayPlane(receiver, simulator),
                start.TailReplayTarget,
                stateGate);
            var handoff = new ClientReadyHandoffService(epoch, binding);
            var ready = new ClientReadyCommittedReceiver(
                handoff, binding, _catalogs.ReadyCommitted);
            return new ClientSessionRuntime(
                epoch,
                plane,
                new ClientSimulationLoop(simulator),
                tail,
                _tailBuffer,
                _journalBacklog,
                ready,
                handoff,
                start.ExpectedReadyToken,
                start.Epoch.Snapshot,
                start.Epoch.SnapshotGeneration,
                start.Epoch.Loader,
                start.Epoch.WorldLoadFence,
                decoder,
                stateGate,
                checkpointCoordinator,
                _ports.ReadyTransport,
                _ports.ReadyAckCodec,
                _ports.LocalWorldResume);
        }

        internal void CreateCursors(ClientSessionStart start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            ValidateCatalogs(start.Epoch.Lease);
            if (start.Simulation.InitialCheckpoint == null)
                throw new InvalidOperationException(
                    "Client cursor construction requires an initial checkpoint.");
            if (!start.Simulation.InitialCheckpoint.Identity.ExactlyEquals(
                    start.RestorePlan.ExpectedCheckpointIdentity))
                throw new InvalidOperationException(
                    "Client cursor identity does not match the restore plan.");
        }

        public ClientSessionRuntime CreateLiveRebind(ClientSessionStart start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            ValidateLiveRebind(start);
            var epoch = new ClientEpochTransaction();
            ClientStepResult prepared = epoch.Prepare(
                start.Epoch.Lease,
                start.Epoch.Snapshot);
            if (prepared.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    "Client existing-world epoch could not be prepared.");
            ClientEpochBinding binding = epoch.Binding;
            _ports.NativeWorldRebind.ValidateExistingWorld(
                new ClientNativeWorldRebindRequest(
                    binding,
                    start.Epoch.Snapshot,
                    start.Simulation.InitialCheckpoint));
            ClientSessionRuntime runtime = CreateRuntime(start, epoch, binding);
            runtime.StartExistingWorldRebind();
            return runtime;
        }

        private void ValidateLiveRebind(ClientSessionStart start)
        {
            ClientRestorePlan plan = start.RestorePlan;
            if (plan.AdmissionMode != AdmissionMode.Reconnect
                || plan.SourceKind != ClientRestoreSourceKind.AppliedCheckpointStore
                || plan.ExecutionKind != ClientRestoreExecutionKind.LiveNativeRebind)
            {
                throw new InvalidOperationException(
                    "Live-native rebind requires the admitted reconnect restore plan.");
            }
            ClientAppliedCheckpoint checkpoint = start.Simulation.InitialCheckpoint;
            if (!checkpoint.Identity.ExactlyEquals(plan.ExpectedCheckpointIdentity)
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    start.TailReplayTarget,
                    plan.TailReplayTarget))
            {
                throw new InvalidOperationException(
                    "Live-native rebind start does not retain the admitted checkpoint.");
            }
            CanonicalSnapshot snapshot = start.Epoch.Snapshot;
            CanonicalEpochGeneration generation = snapshot.Manifest.PrefixAnchor
                .CanonicalGeneration;
            if (generation != checkpoint.Identity.CanonicalGeneration
                || generation != checkpoint.AppliedReceipt.CanonicalGeneration
                || generation != checkpoint.ReceivedCommitment.CanonicalGeneration
                || !start.Epoch.Lease.RegistryFingerprint.Equals(
                    snapshot.Manifest.RegistryFingerprint)
                || !start.Epoch.Lease.ProposalRegistryFingerprint.Equals(
                    snapshot.Manifest.ProposalRegistryFingerprint))
            {
                throw new InvalidOperationException(
                    "Live-native rebind generation or frozen registry identity diverges.");
            }
            ValidateCatalogs(start.Epoch.Lease);
            if (!plan.NativeWorldProof.Matches(start.Epoch.Lease, snapshot))
            {
                throw new InvalidOperationException(
                    "Live-native rebind proof does not identify the authenticated world.");
            }
        }

        private static void ValidateInitialCheckpoint(
            ClientEpochBinding binding,
            ClientAppliedCheckpoint checkpoint,
            JournalPrefixCommitment tailReplayTarget)
        {
            ClientCheckpointRestoreValidator.ValidateForAdmission(
                checkpoint,
                binding,
                tailReplayTarget);
        }

        private void ValidateCatalogs(ClientEpochLease lease)
        {
            if (!_catalogs.Execution.Fingerprint.Equals(
                    lease.RegistryFingerprint)
                || !_catalogs.Proposals.Fingerprint.Equals(
                    lease.ProposalRegistryFingerprint))
                throw new InvalidOperationException(
                    "Client session lease does not match the frozen catalogs.");
        }
    }
}
