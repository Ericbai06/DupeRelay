using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Simulation
{
    public sealed class FreshGenesisTickPorts
    {
        public SyncRegistry Executions { get; }
        public AuthorityCodecSet Codecs { get; }
        public IHostTypedSimulatorPort Simulator { get; }
        public ICanonicalNativeSimulationExecutionPort NativeSimulation { get; }
        public IHostStateHashPort StateHash { get; }

        public FreshGenesisTickPorts(
            SyncRegistry executions,
            AuthorityCodecSet codecs,
            IHostTypedSimulatorPort simulator,
            ICanonicalNativeSimulationExecutionPort nativeSimulation,
            IHostStateHashPort stateHash)
        {
            Executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            Codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
            Simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));
            NativeSimulation = nativeSimulation
                ?? throw new ArgumentNullException(nameof(nativeSimulation));
            StateHash = stateHash ?? throw new ArgumentNullException(nameof(stateHash));
        }
    }

    public sealed class FreshGenesisTickRequest
    {
        public string SnapshotId { get; }
        public string GameBuildId { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CutTick { get; }
        public JournalPrefixCommitment InitialJournalCommitment { get; }
        public CanonicalNativeStepPlan NativeStepPlan { get; }

        public FreshGenesisTickRequest(
            string snapshotId,
            string gameBuildId,
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick,
            JournalPrefixCommitment initialJournalCommitment,
            CanonicalNativeStepPlan nativeStepPlan)
        {
            SnapshotId = CanonicalSnapshotCaptureRequest.RequireIdentity(
                snapshotId, nameof(snapshotId));
            GameBuildId = CanonicalSnapshotCaptureRequest.RequireIdentity(
                gameBuildId, nameof(gameBuildId));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (cutTick <= 0)
                throw new ArgumentOutOfRangeException(nameof(cutTick));
            InitialJournalCommitment = initialJournalCommitment
                ?? throw new ArgumentNullException(nameof(initialJournalCommitment));
            if (initialJournalCommitment.CanonicalGeneration
                    != canonicalGeneration
                || initialJournalCommitment.FrameOrdinal == long.MaxValue
                || initialJournalCommitment.LastPublishedCommandSequence
                    == long.MaxValue)
            {
                throw new ArgumentException(
                    "Fresh genesis J0 cannot advance in the requested generation.",
                    nameof(initialJournalCommitment));
            }
            CanonicalGeneration = canonicalGeneration;
            CutTick = cutTick;
            NativeStepPlan = nativeStepPlan
                ?? throw new ArgumentNullException(nameof(nativeStepPlan));
        }
    }

    public sealed class FreshGenesisTickResult
    {
        public CanonicalCutIdentity CutIdentity { get; }
        public ONIScheduledCommand CutCommand { get; }
        public AuthorityFrame CutCommandEnvelope { get; }
        public TickStartFrame TickStart { get; }
        public AuthorityFrame TickStartEnvelope { get; }
        public TickCompletionFrame TickCompletion { get; }
        public AuthorityFrame TickCompletionEnvelope { get; }
        public CommandPrefixAnchor CutAnchor { get; }
        public AppliedSimulationReceipt HostAppliedReceipt { get; }
        public HostAuthorityPosition Position { get; }
        public JournalPrefixCommitment CompletionHead
            => TickCompletionEnvelope.Commitment;
        public CanonicalTailRestoreState RetainedTail { get; }
        public HostSchedulerRestoreState Scheduler { get; }
        public HostCutCoordinatorRestoreState CutRestore { get; }

        internal FreshGenesisTickResult(
            FreshGenesisTickFrames frames,
            FreshGenesisTickRestore restore)
        {
            ValidateLineage(frames, restore);
            CutIdentity = frames.CutIdentity;
            CutCommand = frames.CutCommand;
            CutCommandEnvelope = frames.CutCommandEnvelope;
            TickStart = frames.TickStart;
            TickStartEnvelope = frames.TickStartEnvelope;
            TickCompletion = frames.TickCompletion;
            TickCompletionEnvelope = frames.TickCompletionEnvelope;
            CutAnchor = restore.CutAnchor;
            HostAppliedReceipt = restore.HostAppliedReceipt;
            Position = restore.Position;
            RetainedTail = restore.RetainedTail;
            Scheduler = restore.Scheduler;
            CutRestore = restore.CutRestore;
        }

        private static void ValidateLineage(
            FreshGenesisTickFrames frames,
            FreshGenesisTickRestore restore)
        {
            JournalPrefixCommitment j0 = frames.InitialJournalCommitment;
            AuthorityFrame j1 = frames.TickStartEnvelope;
            AuthorityFrame j2 = frames.TickCompletionEnvelope;
            if (frames.CutCommandEnvelope != j1
                || j1.Kind != AuthorityFrameKind.TickStart
                || j1.FrameOrdinal != checked(j0.FrameOrdinal + 1)
                || !j1.Envelope.PriorJournalCommitment.Equals(j0)
                || frames.CutIdentity.MarkerFrameOrdinal != j1.FrameOrdinal
                || j2.Kind != AuthorityFrameKind.TickCompletion
                || j2.FrameOrdinal != checked(j1.FrameOrdinal + 1)
                || !j2.Envelope.PriorJournalCommitment.Equals(j1.Commitment)
                || !frames.TickCompletion.RequiredJournalCommitment.Equals(
                    j1.Commitment)
                || !restore.CutAnchor.PrefixCommitment.Equals(j1.Commitment)
                || restore.RetainedTail.ExactEnvelopeBytes.Count != 1
                || !restore.RetainedTail.ExactEnvelopeBytes[0].Equals(
                    j2.CanonicalBytes))
            {
                throw new InvalidOperationException(
                    "Fresh genesis lineage must be exactly J0 -> J1 TickStart -> J2 TickCompletion.");
            }
        }

        public HostAuthorityReplaySeed CreateReplaySeed()
            => new HostAuthorityReplaySeed(
                new HostPeerAuthorityLeaseRestoreState(
                    Array.Empty<HostPeerAuthorityLeaseSeed>(),
                    RetainedTail),
                new HostAuthorityAdmissionRestoreState(
                    Array.Empty<CausalCommitmentSeed>(),
                    nativeAuthorityOrdinal: 0),
                new HostAuthorityExecutionRestoreState(
                    Scheduler,
                    CutRestore));
    }

    public sealed class FreshGenesisTickTransaction
    {
        private readonly GenerationSimulationAggregateOwner _owner;
        private readonly FreshGenesisTickPorts _ports;
        private bool _executed;

        internal FreshGenesisTickTransaction(
            GenerationSimulationAggregateOwner owner,
            FreshGenesisTickPorts ports)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }

        public FreshGenesisTickResult Execute(FreshGenesisTickRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (_executed)
                throw new InvalidOperationException(
                    "A fresh genesis tick transaction is single-use.");
            GenesisSimulationAggregate genesis = _owner.RequireFreshGenesis();
            RequireOwnerRequest(request, genesis);
            _executed = true;
            FreshGenesisTickFrames frames = CreateCommandAndStart(request);
            _ports.Simulator.ExecuteCommands(frames.Execution);
            _ports.NativeSimulation.ExecuteArmedCanonicalPlan(
                request.CanonicalGeneration,
                request.NativeStepPlan);
            ImmutableDigest stateHash = _ports.StateHash.ComputeStateHash(
                frames.Execution,
                // Post-native cut state: taken after ExecuteCommands and the
                // armed canonical plan above, and published as J2's completion
                // hash. It shares tick 1 and sequence 1 with the pre-CUT seal
                // the genesis origin took, which is why the phase exists.
                GameBridge.Simulation.StateHashSealPhase.PostExecution)
                ?? throw new InvalidOperationException(
                    "Fresh genesis state-hash port returned no hash.");
            frames = Complete(frames, stateHash);
            return new FreshGenesisTickResult(
                frames,
                CreateRestore(frames));
        }

        private void RequireOwnerRequest(
            FreshGenesisTickRequest request,
            GenesisSimulationAggregate genesis)
        {
            FreshHostGenesisOrigin origin = genesis.Origin;
            if (request.CanonicalGeneration != _owner.CanonicalGeneration
                || request.CutTick != origin.CutTick
                || !string.Equals(
                    request.SnapshotId, origin.SnapshotId, StringComparison.Ordinal)
                || !string.Equals(
                    request.GameBuildId, origin.GameBuildId, StringComparison.Ordinal)
                || !request.InitialJournalCommitment.Equals(
                    origin.InitialJournalCommitment)
                || !ReferenceEquals(request.NativeStepPlan, genesis.GenesisPlan))
            {
                throw new InvalidOperationException(
                    "Fresh genesis tick request does not belong to its exact generation owner.");
            }
        }

        private FreshGenesisTickFrames CreateCommandAndStart(
            FreshGenesisTickRequest request)
        {
            ISyncRegistration registration = RequireCutRegistration();
            CanonicalCutIdentity cut = CreateCutIdentity(request);
            ImmutablePayload payload = registration.EncodePayload(
                new CanonicalCutPayload(cut));
            var command = new ONIScheduledCommand(
                ProtocolCompatibility.Current,
                request.CanonicalGeneration,
                request.CutTick,
                cut.CutSequence,
                ControlCommandContracts.CutKind,
                CommandScope.Global,
                SyncTargetId.Global(),
                LogicalPeerId.HostSystem,
                "fresh-genesis/control-cut/" + request.SnapshotId,
                payload,
                ControlCommandContracts.CutRegistrationId);
            TickStartFrame start = new TickStartFrame(
                request.CanonicalGeneration,
                request.CutTick,
                command.Sequence,
                _ports.Codecs.Versions.SchedulerVersion,
                _ports.Codecs.Versions.RandomAlgorithmVersion,
                request.NativeStepPlan);
            AuthorityFrame startEnvelope = CreateFrame(
                AuthorityFrameKind.TickStart,
                EncodeExecutableTickStart(start, command),
                request.InitialJournalCommitment,
                command.Sequence);
            var execution = new HostTickExecution(
                request.CanonicalGeneration,
                request.CutTick,
                command.Sequence,
                new[] { command });
            return new FreshGenesisTickFrames(
                request.InitialJournalCommitment,
                cut,
                command,
                startEnvelope,
                start,
                startEnvelope,
                execution);
        }

        private ImmutablePayload EncodeExecutableTickStart(
            TickStartFrame start,
            ONIScheduledCommand command)
            => new ExecutableTickStartCodec(
                _ports.Codecs.TickStart,
                _ports.Codecs.Command,
                _ports.Executions)
                .Encode(start, command);

        private FreshGenesisTickFrames Complete(
            FreshGenesisTickFrames frames,
            ImmutableDigest stateHash)
        {
            GameBridge.Simulation.StateHashCollector.TryFindAuthoritySeal(
                frames.CutCommand.CanonicalGeneration, frames.CutCommand.Tick,
                frames.CutCommand.Sequence, out var correctionSeal);
            var completion = new TickCompletionFrame(
                frames.CutCommand.CanonicalGeneration,
                frames.CutCommand.Tick,
                frames.CutCommand.Sequence,
                stateHash,
                frames.TickStartEnvelope.Commitment,
                _ports.Codecs.Versions.SchedulerVersion,
                _ports.Codecs.Versions.RandomAlgorithmVersion, correctionSeal);
            AuthorityFrame envelope = CreateFrame(
                AuthorityFrameKind.TickCompletion,
                _ports.Codecs.TickCompletion.Encode(completion),
                frames.TickStartEnvelope.Commitment,
                frames.CutCommand.Sequence);
            return frames.WithCompletion(completion, envelope);
        }

        private FreshGenesisTickRestore CreateRestore(
            FreshGenesisTickFrames frames)
        {
            var anchor = new CommandPrefixAnchor(
                frames.CutIdentity.CanonicalGeneration,
                frames.CutIdentity.CutTick,
                frames.CutIdentity.CutSequence,
                frames.CutIdentity.MarkerFrameOrdinal,
                frames.TickStartEnvelope.Commitment);
            var receipt = new AppliedSimulationReceipt(
                LogicalPeerId.HostSystem,
                frames.CutIdentity.CanonicalGeneration,
                frames.CutIdentity.CutTick,
                frames.CutIdentity.CutSequence,
                frames.TickCompletion.StateHash,
                frames.TickStartEnvelope.Commitment);
            var position = new HostAuthorityPosition(
                frames.CutIdentity.CanonicalGeneration,
                new HostAuthorityFrontier(
                    frames.CutIdentity.CutTick,
                    frames.CutIdentity.CutSequence),
                receipt);
            var tail = new CanonicalTailRestoreState(
                anchor,
                new[]
                {
                    frames.TickCompletionEnvelope.CanonicalBytes
                });
            HostSchedulerRestoreState scheduler = CreateScheduler(frames);
            HostCutCoordinatorRestoreState cut = CreateCutRestore(frames, anchor);
            return new FreshGenesisTickRestore(
                anchor, receipt, position, tail, scheduler, cut);
        }

        private HostSchedulerRestoreState CreateScheduler(
            FreshGenesisTickFrames frames)
            => new HostSchedulerRestoreState(
                new HostSchedulerLinearization(
                    frames.CutIdentity.CutTick,
                    checked(frames.CutIdentity.CutTick + 1),
                    tickOpen: false),
                _ports.Codecs.Versions,
                Array.Empty<ONIScheduledCommand>());

        private static HostCutCoordinatorRestoreState CreateCutRestore(
            FreshGenesisTickFrames frames,
            CommandPrefixAnchor anchor)
            => new HostCutCoordinatorRestoreState(
                new HostCutCoordinatorStageRestoreState(
                    CanonicalCutState.Published,
                    new CoordinatorProgressRevision(1)),
                new HostCutCoordinatorPlanRestoreState(
                    frames.CutIdentity,
                    anchor),
                new HostCutCoordinatorExecutionRestoreState(
                    new CanonicalControlExecutionIdentity(
                        frames.CutIdentity.CanonicalGeneration,
                        frames.CutIdentity.CutTick,
                        frames.CutIdentity.CutSequence,
                        CommandKind.ControlCut),
                    restoreExecution: null));

        private CanonicalCutIdentity CreateCutIdentity(
            FreshGenesisTickRequest request)
            => new CanonicalCutIdentity(
                request.SnapshotId,
                request.CanonicalGeneration,
                request.CutTick,
                checked(
                    request.InitialJournalCommitment
                        .LastPublishedCommandSequence + 1),
                checked(request.InitialJournalCommitment.FrameOrdinal + 1),
                ProtocolCompatibility.Current,
                request.GameBuildId);

        private ISyncRegistration RequireCutRegistration()
        {
            if (!_ports.Executions.TryGet(
                    ControlCommandContracts.CutRegistrationId,
                    out ISyncRegistration registration)
                || registration.Kind != CommandKind.ControlCut
                || registration.Scope != CommandScope.Global
                || registration.AuthorityPolicy != AuthorityPolicy.ControlPlane
                || !string.Equals(
                    registration.Descriptor.HandlerId,
                    ControlCommandContracts.CutHandlerId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    registration.Descriptor.ExecutionSchemaId,
                    ControlCommandContracts.CutExecutionSchemaId,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Frozen execution registry lacks the exact ControlCut registration.");
            }
            return registration;
        }

        private AuthorityFrame CreateFrame(
            AuthorityFrameKind kind,
            ImmutablePayload body,
            JournalPrefixCommitment prior,
            long lastPublishedSequence)
        {
            var envelope = new CanonicalAuthorityEnvelope(
                ProtocolCompatibility.Current,
                _ports.Codecs.Envelope.SchemaVersion,
                prior.CanonicalGeneration,
                checked(prior.FrameOrdinal + 1),
                kind,
                prior,
                lastPublishedSequence,
                body);
            ImmutablePayload bytes = _ports.Codecs.Envelope.Encode(envelope);
            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(
                prior,
                envelope.Identity,
                envelope.Body,
                lastPublishedSequence);
            return new AuthorityFrame(envelope, bytes, commitment);
        }
    }

    internal sealed class FreshGenesisTickFrames
    {
        internal JournalPrefixCommitment InitialJournalCommitment { get; }
        internal CanonicalCutIdentity CutIdentity { get; }
        internal ONIScheduledCommand CutCommand { get; }
        internal AuthorityFrame CutCommandEnvelope { get; }
        internal TickStartFrame TickStart { get; }
        internal AuthorityFrame TickStartEnvelope { get; }
        internal HostTickExecution Execution { get; }
        internal TickCompletionFrame TickCompletion { get; }
        internal AuthorityFrame TickCompletionEnvelope { get; }

        internal FreshGenesisTickFrames(
            JournalPrefixCommitment initialJournalCommitment,
            CanonicalCutIdentity cutIdentity,
            ONIScheduledCommand cutCommand,
            AuthorityFrame cutCommandEnvelope,
            TickStartFrame tickStart,
            AuthorityFrame tickStartEnvelope,
            HostTickExecution execution,
            TickCompletionFrame tickCompletion = null,
            AuthorityFrame tickCompletionEnvelope = null)
        {
            InitialJournalCommitment = initialJournalCommitment
                ?? throw new ArgumentNullException(nameof(initialJournalCommitment));
            CutIdentity = cutIdentity;
            CutCommand = cutCommand;
            CutCommandEnvelope = cutCommandEnvelope;
            TickStart = tickStart;
            TickStartEnvelope = tickStartEnvelope;
            Execution = execution;
            TickCompletion = tickCompletion;
            TickCompletionEnvelope = tickCompletionEnvelope;
        }

        internal FreshGenesisTickFrames WithCompletion(
            TickCompletionFrame completion,
            AuthorityFrame envelope)
            => new FreshGenesisTickFrames(
                InitialJournalCommitment,
                CutIdentity,
                CutCommand,
                CutCommandEnvelope,
                TickStart,
                TickStartEnvelope,
                Execution,
                completion,
                envelope);
    }

    internal sealed class FreshGenesisTickRestore
    {
        internal CommandPrefixAnchor CutAnchor { get; }
        internal AppliedSimulationReceipt HostAppliedReceipt { get; }
        internal HostAuthorityPosition Position { get; }
        internal CanonicalTailRestoreState RetainedTail { get; }
        internal HostSchedulerRestoreState Scheduler { get; }
        internal HostCutCoordinatorRestoreState CutRestore { get; }

        internal FreshGenesisTickRestore(
            CommandPrefixAnchor cutAnchor,
            AppliedSimulationReceipt hostAppliedReceipt,
            HostAuthorityPosition position,
            CanonicalTailRestoreState retainedTail,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cutRestore)
        {
            CutAnchor = cutAnchor;
            HostAppliedReceipt = hostAppliedReceipt;
            Position = position;
            RetainedTail = retainedTail;
            Scheduler = scheduler;
            CutRestore = cutRestore;
        }
    }
}
