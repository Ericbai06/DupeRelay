using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.Host
{
    public sealed class AuthorityCodecSet
    {
        public CommandCodec Command { get; }
        public AuthorityTickCodecSet Tick { get; }
        public AuthorityFrameEnvelopeCodec Envelope { get; }
        public TickStartFrameCodec TickStart => Tick.Start;
        public TickCompletionFrameCodec TickCompletion => Tick.Completion;
        public HostDeterminismVersions Versions => Tick.Versions;

        public AuthorityCodecSet(
            CommandCodec command,
            AuthorityTickCodecSet tick,
            AuthorityFrameEnvelopeCodec envelope)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Tick = tick ?? throw new ArgumentNullException(nameof(tick));
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
        }
    }

    public sealed class AuthorityTickCodecSet
    {
        public TickStartFrameCodec Start { get; }
        public TickCompletionFrameCodec Completion { get; }
        public HostDeterminismVersions Versions { get; }

        public AuthorityTickCodecSet(
            TickStartFrameCodec start,
            TickCompletionFrameCodec completion,
            HostDeterminismVersions versions)
        {
            Start = start ?? throw new ArgumentNullException(nameof(start));
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
            Versions = versions ?? throw new ArgumentNullException(nameof(versions));
        }
    }

    public sealed class HostDeterminismVersions
    {
        public int SchedulerVersion { get; }
        public int RandomAlgorithmVersion { get; }

        public HostDeterminismVersions(int schedulerVersion, int randomAlgorithmVersion)
        {
            if (schedulerVersion <= 0 || randomAlgorithmVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(schedulerVersion));
            SchedulerVersion = schedulerVersion;
            RandomAlgorithmVersion = randomAlgorithmVersion;
        }
    }

    public sealed class HostAuthorityConfiguration
    {
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }
        public ProposalRegistry Proposals { get; }
        public SyncRegistry Registry { get; }
        public AuthorityCodecSet Codecs { get; }

        public HostAuthorityConfiguration(
            int protocolVersion,
            string gameBuildId,
            ProposalRegistry proposals,
            SyncRegistry registry,
            AuthorityCodecSet codecs)
        {
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion), "Host authority requires Protocol 13.");
            ProtocolVersion = protocolVersion;
            if (string.IsNullOrWhiteSpace(gameBuildId))
                throw new ArgumentException(
                    "Exact game build id is required.",
                    nameof(gameBuildId));
            GameBuildId = gameBuildId;
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (!Proposals.ExecutionRegistryFingerprint.Equals(Registry.Fingerprint))
                throw new ArgumentException(
                    "Proposal catalog was not frozen against the exact execution registry.",
                    nameof(proposals));
            Codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
        }
    }

    public sealed class HostAuthorityFrontier
    {
        public long CurrentTick { get; }
        public long LastExecutedSequence { get; }

        public HostAuthorityFrontier(long currentTick, long lastExecutedSequence)
        {
            if (currentTick < 0 || lastExecutedSequence < 0) throw new ArgumentOutOfRangeException(nameof(currentTick));
            CurrentTick = currentTick;
            LastExecutedSequence = lastExecutedSequence;
        }
    }

    public sealed class HostAuthorityPosition
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public HostAuthorityFrontier Frontier { get; }
        public AppliedSimulationReceipt HostAppliedReceipt { get; }
        public long CurrentTick => Frontier.CurrentTick;
        public long LastExecutedSequence => Frontier.LastExecutedSequence;

        public HostAuthorityPosition(
            CanonicalEpochGeneration canonicalGeneration,
            HostAuthorityFrontier frontier,
            AppliedSimulationReceipt hostAppliedReceipt)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            CanonicalGeneration = canonicalGeneration;
            Frontier = frontier ?? throw new ArgumentNullException(nameof(frontier));
            HostAppliedReceipt = hostAppliedReceipt ?? throw new ArgumentNullException(nameof(hostAppliedReceipt));
            if (!hostAppliedReceipt.Peer.Equals(LogicalPeerId.HostSystem)
                || hostAppliedReceipt.CanonicalGeneration != canonicalGeneration
                || hostAppliedReceipt.CompletedTick != frontier.CurrentTick
                || hostAppliedReceipt.LastExecutedSequence != frontier.LastExecutedSequence)
                throw new ArgumentException("Host receipt must match the initial authority frontier.", nameof(hostAppliedReceipt));
        }
    }

    public sealed class HostAuthorityLifecycleBinding
        : IEquatable<HostAuthorityLifecycleBinding>
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public string LifecycleBindingId { get; }

        internal HostAuthorityLifecycleBinding(
            CanonicalEpochGeneration canonicalGeneration,
            string lifecycleBindingId)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(canonicalGeneration));
            if (string.IsNullOrWhiteSpace(lifecycleBindingId))
                throw new ArgumentException(
                    "Host lifecycle binding id is required.",
                    nameof(lifecycleBindingId));
            CanonicalGeneration = canonicalGeneration;
            LifecycleBindingId = lifecycleBindingId;
        }

        public bool Equals(HostAuthorityLifecycleBinding other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && string.Equals(
                    LifecycleBindingId,
                    other.LifecycleBindingId,
                    StringComparison.Ordinal);

        public override bool Equals(object obj)
            => Equals(obj as HostAuthorityLifecycleBinding);

        public override int GetHashCode()
        {
            unchecked
            {
                return CanonicalGeneration.GetHashCode() * 397
                    ^ StringComparer.Ordinal.GetHashCode(LifecycleBindingId);
            }
        }
    }

    public interface IHostAuthorityTerminalPort
    {
        void TeardownTerminalGeneration(
            HostAuthorityLifecycleBinding binding,
            HostAuthorityFailureCode failure);
        void TeardownClosedGeneration(
            HostAuthorityLifecycleBinding binding);
    }

    public sealed class HostAdmissionPorts
    {
        public ITrustedProposalValidator Validator { get; }
        public IReconnectCredentialAuthority ReconnectCredentials { get; }
        public HostCommandPlannerRegistry Planners { get; }
        public IHostNativeCapturePlanner NativeCapturePlanner { get; }
        public IHostNativeObservationPort NativeObservations { get; }
        public SessionAdmissionPorts Session { get; }
        public HostAdmissionPorts(
            ITrustedProposalValidator validator,
            IReconnectCredentialAuthority reconnectCredentials,
            HostCommandPlannerRegistry planners,
            IHostNativeCapturePlanner nativeCapturePlanner,
            IHostNativeObservationPort nativeObservations,
            SessionAdmissionPorts sessionAdmission)
        {
            Validator = validator ?? throw new ArgumentNullException(nameof(validator));
            ReconnectCredentials = reconnectCredentials
                ?? throw new ArgumentNullException(nameof(reconnectCredentials));
            Planners = planners ?? throw new ArgumentNullException(nameof(planners));
            NativeCapturePlanner = nativeCapturePlanner
                ?? throw new ArgumentNullException(nameof(nativeCapturePlanner));
            NativeObservations = nativeObservations
                ?? throw new ArgumentNullException(nameof(nativeObservations));
            Session = sessionAdmission
                ?? throw new ArgumentNullException(nameof(sessionAdmission));
        }
    }

    public sealed class HostPublicationPorts
    {
        public IAuthenticatedAuthorityTransportRegistry Transport { get; }
        public IAuthorityDispatchHandoffDispatcher Dispatcher { get; }
        public IReadyCommitTokenIssuer ReadyTokens { get; }
        public ReadyPreparedMessageCodec ReadyPreparedCodec { get; }
        public ReadyCommittedMessageCodec ReadyCommittedCodec { get; }
        public IHostAuthorityTerminalPort Terminal { get; }
        public HostPublicationPorts(
            IAuthenticatedAuthorityTransportRegistry transport,
            IAuthorityDispatchHandoffDispatcher dispatcher,
            IReadyCommitTokenIssuer readyTokens,
            ReadyPreparedMessageCodec readyPreparedCodec,
            ReadyCommittedMessageCodec readyCommittedCodec,
            IHostAuthorityTerminalPort terminal)
        {
            Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            ReadyTokens = readyTokens ?? throw new ArgumentNullException(nameof(readyTokens));
            ReadyPreparedCodec = readyPreparedCodec
                ?? throw new ArgumentNullException(nameof(readyPreparedCodec));
            ReadyCommittedCodec = readyCommittedCodec
                ?? throw new ArgumentNullException(nameof(readyCommittedCodec));
            Terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        }
    }

    public sealed class HostSimulationPorts
    {
        public IHostTypedSimulatorPort Simulator { get; }
        public IHostStateHashPort StateHash { get; }
        public IZeroCommandTickRandomPort ZeroCommandRandom { get; }
        public IHostWorldLifecycleActivationPort WorldActivation { get; }
        public HostSimulationPorts(
            IHostTypedSimulatorPort simulator,
            IHostStateHashPort stateHash,
            IZeroCommandTickRandomPort zeroCommandRandom,
            IHostWorldLifecycleActivationPort worldActivation)
        {
            Simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));
            StateHash = stateHash ?? throw new ArgumentNullException(nameof(stateHash));
            ZeroCommandRandom = zeroCommandRandom
                ?? throw new ArgumentNullException(nameof(zeroCommandRandom));
            WorldActivation = worldActivation ?? throw new ArgumentNullException(nameof(worldActivation));
        }
    }

    public sealed class HostAuthorityPorts
    {
        public HostAdmissionPorts Admission { get; }
        public HostPublicationPorts Publication { get; }
        public HostSimulationPorts Simulation { get; }
        public IHostAuthorityLifecycleBindingProjection LifecycleBindings { get; }
        public HostAuthorityPorts(
            HostAdmissionPorts admission,
            HostPublicationPorts publication,
            HostSimulationPorts simulation,
            IHostAuthorityLifecycleBindingProjection lifecycleBindings)
        {
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Publication = publication ?? throw new ArgumentNullException(nameof(publication));
            Simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            LifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
        }
    }
}
