using System;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client.Session
{
    public enum ClientEpochState
    {
        Unbound = 1,
        Loading = 2,
        SnapshotValidated = 3,
        ReplayingTail = 4,
        Prepared = 5,
        Gameplay = 6,
        Frozen = 7,
        Terminal = 8,

        /// <summary>
        /// Parked at a canonical join point while this peer reloads the
        /// artifact the host cut at the join-point tick.
        /// </summary>
        /// <remarks>
        /// A distinct state rather than a return to <see cref="Loading"/>.
        /// Loading is the cold-join state, and the ladder out of it --
        /// SnapshotValidated, ReplayingTail, Prepared, Gameplay -- is the Ready
        /// handoff. Admitting a Loading-to-Gameplay edge so that a join-point
        /// reload could come back would also let a cold joiner reach Gameplay
        /// without validating its snapshot, replaying its tail or proving
        /// Ready, which is the entire admission contract. This state has
        /// exactly two edges, both to and from Gameplay, and
        /// ClientSessionSlot.Begin's existing "not Gameplay, skip" is what
        /// parks the tick.
        /// </remarks>
        ReloadingAtJoinPoint = 9
    }

    public sealed class ClientLeaseIdentity
    {
        public string CapabilityId { get; }

        public ClientLeaseIdentity(string capabilityId)
        {
            CapabilityId = ClientEpochLease.Require(capabilityId, nameof(capabilityId));
        }
    }

    public sealed class ClientTransportLease
    {
        public ConnectionBinding Connection { get; }
        public LeaseBinding LeaseBinding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public string BarrierOwnerId { get; }
        public string TailOwnerId { get; }
        public string WorldFenceId { get; }

        public ClientTransportLease(
            ConnectionBinding connection,
            LeaseBinding leaseBinding,
            PeerLeaseRevision leaseRevision,
            string barrierOwnerId,
            string tailOwnerId,
            string worldFenceId)
        {
            Connection = connection
                ?? throw new ArgumentNullException(nameof(connection));
            LeaseBinding = leaseBinding
                ?? throw new ArgumentNullException(nameof(leaseBinding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            BarrierOwnerId = ClientEpochLease.Require(
                barrierOwnerId, nameof(barrierOwnerId));
            TailOwnerId = ClientEpochLease.Require(
                tailOwnerId, nameof(tailOwnerId));
            WorldFenceId = ClientEpochLease.Require(worldFenceId, nameof(worldFenceId));
        }
    }

    public sealed class ClientEpochLease
    {
        public string CapabilityId { get; }
        public ConnectionBinding Connection { get; }
        public LeaseBinding LeaseBinding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public string BarrierOwnerId { get; }
        public string TailOwnerId { get; }
        public string WorldFenceId { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint RegistryFingerprint { get; }

        public ClientEpochLease(
            ClientLeaseIdentity identity,
            ClientTransportLease transport,
            ClientRegistryLease registries)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (transport == null)
                throw new ArgumentNullException(nameof(transport));
            CapabilityId = identity.CapabilityId;
            Connection = transport.Connection;
            LeaseBinding = transport.LeaseBinding;
            LeaseRevision = transport.LeaseRevision;
            BarrierOwnerId = transport.BarrierOwnerId;
            TailOwnerId = transport.TailOwnerId;
            WorldFenceId = transport.WorldFenceId;
            if (registries == null)
                throw new ArgumentNullException(nameof(registries));
            ProposalRegistryFingerprint = registries.Proposal;
            RegistryFingerprint = registries.Execution;
        }

        internal bool HasSameIdentity(ClientEpochLease other)
        {
            return other != null
                && CapabilityId == other.CapabilityId
                && Connection.Equals(other.Connection)
                && LeaseBinding.Equals(other.LeaseBinding)
                && LeaseRevision == other.LeaseRevision
                && BarrierOwnerId == other.BarrierOwnerId
                && TailOwnerId == other.TailOwnerId
                && WorldFenceId == other.WorldFenceId
                && ProposalRegistryFingerprint.Equals(
                    other.ProposalRegistryFingerprint)
                && RegistryFingerprint.Equals(other.RegistryFingerprint);
        }

        internal static string Require(string value, string parameterName)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException("Epoch identity value is required.", parameterName)
                : value;
    }

    public sealed class ClientRegistryLease
    {
        public ProposalRegistryFingerprint Proposal { get; }
        public SyncRegistryFingerprint Execution { get; }

        public ClientRegistryLease(
            ProposalRegistryFingerprint proposal,
            SyncRegistryFingerprint execution)
        {
            Proposal = proposal ?? throw new ArgumentNullException(nameof(proposal));
            Execution = execution ?? throw new ArgumentNullException(nameof(execution));
        }
    }

    public sealed class ClientEpochBinding
    {
        public ClientEpochLease Lease { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long MarkerOrdinal => SnapshotCommitment.FrameOrdinal;
        public string SnapshotId { get; }
        public JournalPrefixCommitment SnapshotCommitment { get; }

        public ClientEpochBinding(ClientEpochLease lease, CanonicalSnapshotManifest manifest)
        {
            Lease = lease ?? throw new ArgumentNullException(nameof(lease));
            if (manifest == null)
                throw new ArgumentNullException(nameof(manifest));
            if (!lease.RegistryFingerprint.Equals(manifest.RegistryFingerprint))
                throw new ArgumentException("Lease and snapshot registry fingerprints differ.", nameof(manifest));
            if (!lease.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint))
                throw new ArgumentException(
                    "Lease and snapshot proposal fingerprints differ.",
                    nameof(manifest));
            CanonicalGeneration = manifest.PrefixAnchor.CanonicalGeneration;
            SnapshotId = manifest.SnapshotId;
            SnapshotCommitment = manifest.PrefixAnchor.PrefixCommitment;
        }

        public bool Matches(CanonicalSnapshotManifest manifest)
        {
            return manifest != null
                && SnapshotId == manifest.SnapshotId
                && CanonicalGeneration == manifest.PrefixAnchor.CanonicalGeneration
                && Lease.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                && Lease.RegistryFingerprint.Equals(manifest.RegistryFingerprint)
                && JournalCommitmentEquals(
                    SnapshotCommitment,
                    manifest.PrefixAnchor.PrefixCommitment);
        }

        internal bool HasSameIdentity(ClientEpochBinding other)
        {
            return other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && SnapshotId == other.SnapshotId
                && Lease.HasSameIdentity(other.Lease)
                && JournalCommitmentEquals(SnapshotCommitment, other.SnapshotCommitment);
        }

        private static bool JournalCommitmentEquals(
            JournalPrefixCommitment left,
            JournalPrefixCommitment right)
        {
            return left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.LastPublishedCommandSequence == right.LastPublishedCommandSequence
                && left.PrefixDigest.Equals(right.PrefixDigest);
        }
    }

    public sealed class ClientEpochTransaction
    {
        private readonly object _gate = new object();
        private ClientEpochBinding _binding;
        private ClientEpochState _state = ClientEpochState.Unbound;

        public ClientEpochState State { get { lock (_gate) return _state; } }
        public ClientEpochBinding Binding { get { lock (_gate) return _binding; } }

        public ClientStepResult Prepare(
            ClientEpochLease lease,
            CanonicalSnapshot snapshot)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            CanonicalEpochGeneration candidateGeneration =
                snapshot.Manifest.PrefixAnchor.CanonicalGeneration;
            lock (_gate)
            {
                if (_binding != null && candidateGeneration < _binding.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
            }
            ClientEpochBinding candidate = new ClientEpochBinding(lease, snapshot.Manifest);
            lock (_gate)
            {
                ClientStepResult admission = Admit(candidate);
                if (admission.Status != ClientStepStatus.Accepted)
                    return admission;
                _binding = candidate;
                _state = ClientEpochState.Loading;
            }

            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        public ClientStepResult CompleteAfterNativeSpawn(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            SnapshotLoadCoordinator loader,
            NativeWorldLoadCompletion completion)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (loader == null)
                throw new ArgumentNullException(nameof(loader));
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            ClientEpochBinding candidate;
            lock (_gate)
            {
                candidate = _binding;
                if (candidate == null || _state != ClientEpochState.Loading)
                    return Terminal(
                        ClientFailureCode.InvalidStateTransition,
                        "Client epoch is not awaiting native world spawn.");
            }
            ClientStepResult result = loader.CompleteAfterNativeSpawn(
                snapshot, candidate, snapshotGeneration, completion);
            lock (_gate)
            {
                if (!ReferenceEquals(_binding, candidate))
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                _state = result.Status == ClientStepStatus.Applied
                    ? ClientEpochState.SnapshotValidated
                    : result.Status == ClientStepStatus.Frozen
                        ? ClientEpochState.Frozen
                        : ClientEpochState.Terminal;
            }
            return result;
        }

        public ClientStepResult Transition(
            ClientEpochBinding binding,
            ClientEpochState expected,
            ClientEpochState next)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            lock (_gate)
            {
                if (!ReferenceEquals(_binding, binding))
                    return _binding != null
                        && binding.CanonicalGeneration < _binding.CanonicalGeneration
                        ? ClientStepResult.Of(ClientStepStatus.Ignored)
                        : Terminal(
                            ClientFailureCode.EpochConflict,
                            "Client epoch binding does not own this transition.");
                if (_state != expected || !IsAllowed(expected, next))
                    return Terminal(
                        ClientFailureCode.InvalidStateTransition,
                        "Client epoch transition is not allowed.");
                _state = next;
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            }
        }

        private ClientStepResult Admit(ClientEpochBinding candidate)
        {
            if (_binding == null)
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            if (candidate.CanonicalGeneration < _binding.CanonicalGeneration)
                return ClientStepResult.Of(ClientStepStatus.Ignored);
            if (candidate.CanonicalGeneration == _binding.CanonicalGeneration)
            {
                if (_binding.HasSameIdentity(candidate))
                    return ClientStepResult.Of(ClientStepStatus.Duplicate);
                return Terminal(
                    ClientFailureCode.EpochConflict,
                    "The current generation was rebound to a different epoch identity.");
            }
            if (_state == ClientEpochState.Loading)
                return Terminal(
                    ClientFailureCode.EpochConflict,
                    "A newer generation cannot replace an in-flight native snapshot load.");
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        private ClientStepResult Terminal(ClientFailureCode code, string detail)
        {
            _state = ClientEpochState.Terminal;
            return ClientStepResult.Terminal(code, detail);
        }

        private static bool IsAllowed(ClientEpochState current, ClientEpochState next)
        {
            return (current, next) switch
            {
                (ClientEpochState.SnapshotValidated, ClientEpochState.ReplayingTail) => true,
                (ClientEpochState.ReplayingTail, ClientEpochState.Prepared) => true,
                (ClientEpochState.Prepared, ClientEpochState.Gameplay) => true,
                (ClientEpochState.Gameplay, ClientEpochState.ReloadingAtJoinPoint)
                    => true,
                (ClientEpochState.ReloadingAtJoinPoint, ClientEpochState.Gameplay)
                    => true,
                (_, ClientEpochState.Frozen) => true,
                (_, ClientEpochState.Terminal) => true,
                _ => false
            };
        }
    }
}
