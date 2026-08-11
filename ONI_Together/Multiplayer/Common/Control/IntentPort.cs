using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Control
{
    public enum IntentSubmissionRole
    {
        HostAuthorityLocal = 1,
        RemoteClientTransport = 2
    }

    public sealed class ClientIntent
    {
        public ProposalRegistryId ProposalId { get; }
        public string CausalKey { get; }
        public ImmutablePayload ProposalBytes { get; }

        public ClientIntent(
            ProposalRegistryId proposalId,
            string causalKey,
            ImmutablePayload proposalBytes)
        {
            ProposalId = proposalId ?? throw new ArgumentNullException(nameof(proposalId));
            if (string.IsNullOrWhiteSpace(causalKey)
                || causalKey.Length
                    > CanonicalWireProtocol
                        .MaximumClientIntentCausalKeyCharacters)
                throw new ArgumentException(
                    "A bounded canonical causal key is required.",
                    nameof(causalKey));
            CausalKey = causalKey;
            if (proposalBytes == null)
                throw new ArgumentNullException(nameof(proposalBytes));
            if (proposalBytes.Length == 0
                || proposalBytes.Length
                    > CanonicalWireProtocol.MaximumClientProposalBytes)
                throw new ArgumentException(
                    "Canonical proposal bytes are absent or oversized.",
                    nameof(proposalBytes));
            ProposalBytes = new ImmutablePayload(proposalBytes.ToArray());
        }
    }

    public interface IIntentPort
    {
        IntentSubmissionRole Role { get; }
        IntentSubmissionOutcome Submit(ClientIntent intent);
    }

    public enum IntentSubmissionDisposition
    {
        Queued = 1,
        Rejected = 2,
        Unavailable = 3
    }

    public enum IntentSubmissionFailureCode
    {
        None = 0,
        InvalidIntent = 1,
        TransportUnavailable = 2,
        TransportRejected = 3
    }

    public sealed class IntentSubmissionOutcome
    {
        public ProposalRegistryId ProposalId { get; }
        public string CausalKey { get; }
        public IntentSubmissionDisposition Disposition { get; }
        public IntentSubmissionFailureCode FailureCode { get; }
        public string Detail { get; }

        public IntentSubmissionOutcome(
            ProposalRegistryId proposalId,
            string causalKey,
            IntentSubmissionDisposition disposition,
            IntentSubmissionFailureCode failureCode,
            string detail)
        {
            ProposalId = proposalId ?? throw new ArgumentNullException(nameof(proposalId));
            if (string.IsNullOrWhiteSpace(causalKey)
                || causalKey.Length
                    > CanonicalWireProtocol
                        .MaximumClientIntentCausalKeyCharacters)
                throw new ArgumentException(
                    "A bounded canonical causal key is required.",
                    nameof(causalKey));
            if (!Enum.IsDefined(typeof(IntentSubmissionDisposition), disposition))
                throw new ArgumentOutOfRangeException(nameof(disposition));
            if (!Enum.IsDefined(typeof(IntentSubmissionFailureCode), failureCode))
                throw new ArgumentOutOfRangeException(nameof(failureCode));
            if ((disposition == IntentSubmissionDisposition.Queued)
                != (failureCode == IntentSubmissionFailureCode.None))
                throw new ArgumentException(
                    "Queued ingress has no failure, and non-queued ingress requires one.",
                    nameof(failureCode));
            ProposalId = proposalId;
            CausalKey = causalKey;
            Disposition = disposition;
            FailureCode = failureCode;
            Detail = detail ?? string.Empty;
        }
    }

    public enum ReadOnlyQueryAvailability
    {
        Available = 1,
        Unavailable = 2
    }

    public sealed class SessionStatus
    {
        public ReadOnlyQueryAvailability Availability { get; }
        public CanonicalEpochGeneration? CanonicalGeneration { get; }
        public ConnectionGeneration? ConnectionGeneration { get; }
        public string Detail { get; }

        public SessionStatus(
            ReadOnlyQueryAvailability availability,
            CanonicalEpochGeneration? canonicalGeneration,
            ConnectionGeneration? connectionGeneration,
            string detail)
        {
            if (!Enum.IsDefined(typeof(ReadOnlyQueryAvailability), availability))
                throw new ArgumentOutOfRangeException(nameof(availability));
            if (availability == ReadOnlyQueryAvailability.Available
                && !canonicalGeneration.HasValue)
                throw new ArgumentException(
                    "An available session status requires a canonical generation.",
                    nameof(canonicalGeneration));
            Availability = availability;
            CanonicalGeneration = canonicalGeneration;
            ConnectionGeneration = connectionGeneration;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class ReplayStatus
    {
        public ReadOnlyQueryAvailability Availability { get; }
        public CanonicalEpochGeneration? CanonicalGeneration { get; }
        public long LastAppliedTick { get; }
        public long LastExecutedSequence { get; }
        public ImmutableDigest StateHash { get; }
        public string Detail { get; }

        public ReplayStatus(
            ReadOnlyQueryAvailability availability,
            CanonicalEpochGeneration? canonicalGeneration,
            long lastAppliedTick,
            long lastExecutedSequence,
            ImmutableDigest stateHash,
            string detail)
        {
            if (!Enum.IsDefined(typeof(ReadOnlyQueryAvailability), availability))
                throw new ArgumentOutOfRangeException(nameof(availability));
            if (lastAppliedTick < 0 || lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastAppliedTick));
            if (availability == ReadOnlyQueryAvailability.Available
                && (!canonicalGeneration.HasValue || stateHash == null))
                throw new ArgumentException(
                    "An available replay status requires a generation and state hash.");
            Availability = availability;
            CanonicalGeneration = canonicalGeneration;
            LastAppliedTick = lastAppliedTick;
            LastExecutedSequence = lastExecutedSequence;
            StateHash = stateHash;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class CandidateStatus
    {
        public ReadOnlyQueryAvailability Availability { get; }
        public LogicalPeerId Candidate { get; }
        public CanonicalEpochGeneration? CanonicalGeneration { get; }
        public string Detail { get; }

        public CandidateStatus(
            ReadOnlyQueryAvailability availability,
            LogicalPeerId candidate,
            CanonicalEpochGeneration? canonicalGeneration,
            string detail)
        {
            if (!Enum.IsDefined(typeof(ReadOnlyQueryAvailability), availability))
                throw new ArgumentOutOfRangeException(nameof(availability));
            if (availability == ReadOnlyQueryAvailability.Available
                && (candidate == null || !canonicalGeneration.HasValue))
                throw new ArgumentException(
                    "An available candidate status requires peer and generation.");
            Availability = availability;
            Candidate = candidate;
            CanonicalGeneration = canonicalGeneration;
            Detail = detail ?? string.Empty;
        }
    }

    public interface IReadOnlyQueryPort
    {
        SessionStatus GetSessionStatus();
        ReplayStatus GetReplayStatus();
        CandidateStatus GetCandidateStatus(LogicalPeerId candidate);
    }

    public interface IClientProposalTransportPort
    {
        bool TrySend(ImmutablePayload canonicalEnvelopeBytes);
    }

    /// <summary>
    /// Carries the client's leg of the Ready handoff back to the host.
    /// </summary>
    /// <remarks>
    /// The host had no way to hear it. Ready is a four-step handshake -- the
    /// host prepares, the client acknowledges, the host commits, the client
    /// admits -- and only the two host-to-client legs were ever sent, so
    /// PrepareReady, AcknowledgeReady and CommitReady all sat on the host with
    /// no caller and every join stopped at "awaiting ReadyCommitted".
    /// </remarks>
    public interface IClientReadyTransportPort
    {
        bool TrySend(ImmutablePayload canonicalMessageBytes);
    }
}
