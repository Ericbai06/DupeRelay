using System;
using System.Text;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public static class SessionControlProtocol
    {
        // 4 adds the hello's mandatory lobby password proof. Bumped rather than
        // appended silently: a peer speaking 3 has no proof field, and the only
        // safe reading of one is "refuse", which is what an unsupported schema
        // already does at decode.
        public const int CurrentSchemaVersion = 5;
        public const int MaximumMessageBytes = 262144;
    }

    public enum SessionControlDiscriminant
    {
        Hello = 1,
        Admission = 2,

        /// <summary>The host's answer to a hello it will not admit.</summary>
        Refusal = 4,

        /// <summary>
        /// A live client telling the host how far behind it is and how long its
        /// frames are taking.
        /// </summary>
        /// <remarks>
        /// Without it the host has no way to know a peer is drowning: it ran
        /// free at whatever speed the local game asked for, the slower peer fell
        /// behind by tens of ticks a second, and its pending ledger overflowed
        /// into a terminal in about sixteen seconds. Pressing fast-forward was
        /// enough to disconnect everyone slower than the host.
        /// </remarks>
        Progress = 5,

        /// <summary>
        /// The authority's answer to a proposal it refused, sent back to the
        /// peer that submitted it.
        /// </summary>
        /// <remarks>
        /// A refusal is a domain outcome, not a transport event, and it belongs
        /// at the origin of the action. Without this it existed only in the
        /// host's own log: a player on a client machine whose dig or priority
        /// change the authority rejected saw the action quietly not happen,
        /// with nothing anywhere on their own machine saying why.
        /// </remarks>
        ProposalRefusal = 6
    }

    public interface ISessionControlMessage
    {
        SessionControlDiscriminant Discriminant { get; }
    }

    public sealed class FrozenManifest
    {
        public const int MaximumBytes = 262144;
        public ImmutablePayload Bytes { get; }
        public ImmutableDigest Digest => Bytes.Digest;

        public FrozenManifest(ImmutablePayload bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumBytes)
                throw new ArgumentException("A bounded frozen manifest is required.", nameof(bytes));
            Bytes = new ImmutablePayload(bytes.ToArray());
        }
    }

    public sealed class ClientHello : ISessionControlMessage
    {
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }
        public FrozenManifest FrozenManifest { get; }

        /// <summary>
        /// This joiner's proof of the lobby password it was given.
        /// </summary>
        /// <remarks>
        /// Mandatory, and mandatory for a reason: a hello that could omit it
        /// would give the host a third case to handle next to match and
        /// mismatch, and the only two ways to handle a missing field are to
        /// refuse -- which is what a mismatch already does -- or to skip the
        /// check, which is the shape every "looks locked, lets anyone in"
        /// defect takes. The codec reads a fixed 32 bytes, so a hello without
        /// one does not decode at all.
        /// </remarks>
        public LobbyPasswordProof LobbyPassword { get; }

        public SessionControlDiscriminant Discriminant
            => SessionControlDiscriminant.Hello;

        public ClientHello(
            int protocolVersion,
            string gameBuildId,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint executionRegistryFingerprint,
            FrozenManifest frozenManifest,
            LobbyPasswordProof lobbyPassword)
        {
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            ProtocolVersion = protocolVersion;
            GameBuildId = SessionControlValues.RequireIdentity(
                gameBuildId, nameof(gameBuildId));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            ExecutionRegistryFingerprint = executionRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(executionRegistryFingerprint));
            FrozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
            LobbyPassword = lobbyPassword
                ?? throw new ArgumentNullException(nameof(lobbyPassword));
        }
    }

    public sealed class LeaseBinding : IEquatable<LeaseBinding>
    {
        public string LeaseBindingId { get; }
        public ConnectionGeneration ConnectionGeneration { get; }

        public LeaseBinding(
            string leaseBindingId,
            ConnectionGeneration connectionGeneration)
        {
            LeaseBindingId = SessionControlValues.RequireIdentity(
                leaseBindingId, nameof(leaseBindingId));
            if (connectionGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(connectionGeneration));
            ConnectionGeneration = connectionGeneration;
        }

        public static LeaseBinding FromTrustedConnection(ConnectionBinding binding)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            return new LeaseBinding(binding.BindingId, binding.ConnectionGeneration);
        }

        public bool Equals(LeaseBinding other)
            => other != null
                && ConnectionGeneration == other.ConnectionGeneration
                && string.Equals(LeaseBindingId, other.LeaseBindingId, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as LeaseBinding);
        public override int GetHashCode()
        {
            unchecked
            {
                return StringComparer.Ordinal.GetHashCode(LeaseBindingId) * 397
                    ^ ConnectionGeneration.GetHashCode();
            }
        }
    }

    public sealed class SnapshotManifestIdentity
    {
        public string SnapshotId { get; }
        public string GameBuildId { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }
        public ImmutableDigest ManifestDigest { get; }

        public SnapshotManifestIdentity(
            string snapshotId,
            string gameBuildId,
            SnapshotGeneration snapshotGeneration,
            CanonicalEpochGeneration canonicalGeneration,
            CommandPrefixAnchor prefixAnchor,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint executionRegistryFingerprint,
            ImmutableDigest manifestDigest)
        {
            SnapshotId = SessionControlValues.RequireIdentity(snapshotId, nameof(snapshotId));
            GameBuildId = SessionControlValues.RequireIdentity(gameBuildId, nameof(gameBuildId));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            PrefixAnchor = prefixAnchor ?? throw new ArgumentNullException(nameof(prefixAnchor));
            if (PrefixAnchor.CanonicalGeneration != canonicalGeneration)
                throw new ArgumentException(
                    "Snapshot manifest anchor must retain the exact canonical generation.",
                    nameof(prefixAnchor));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            ExecutionRegistryFingerprint = executionRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(executionRegistryFingerprint));
            ManifestDigest = manifestDigest ?? throw new ArgumentNullException(nameof(manifestDigest));
            SnapshotGeneration = snapshotGeneration;
            CanonicalGeneration = canonicalGeneration;
        }
    }

    public sealed class SnapshotTransferIdentity
    {
        public string TransferId { get; }
        public SnapshotManifestIdentity Manifest { get; }
        public ImmutableDigest TransferDigest { get; }

        public SnapshotTransferIdentity(
            string transferId,
            SnapshotManifestIdentity manifest,
            ImmutableDigest transferDigest)
        {
            TransferId = SessionControlValues.RequireIdentity(transferId, nameof(transferId));
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            TransferDigest = transferDigest ?? throw new ArgumentNullException(nameof(transferDigest));
        }
    }

    public sealed class SessionCapacities
    {
        public int MaximumAuthorityFrameBytes { get; }
        public int MaximumCommandBytes { get; }
        public int MaximumProposalBytes { get; }
        public int MaximumReadyHandoffBytes { get; }

        public SessionCapacities(
            int maximumAuthorityFrameBytes,
            int maximumCommandBytes,
            int maximumProposalBytes,
            int maximumReadyHandoffBytes)
        {
            MaximumAuthorityFrameBytes = SessionControlValues.RequireCapacity(
                maximumAuthorityFrameBytes, nameof(maximumAuthorityFrameBytes));
            MaximumCommandBytes = SessionControlValues.RequireCapacity(
                maximumCommandBytes, nameof(maximumCommandBytes));
            MaximumProposalBytes = SessionControlValues.RequireCapacity(
                maximumProposalBytes, nameof(maximumProposalBytes));
            MaximumReadyHandoffBytes = SessionControlValues.RequireCapacity(
                maximumReadyHandoffBytes, nameof(maximumReadyHandoffBytes));
        }
    }

    public sealed class ClientAdmission : ISessionControlMessage
    {
        public AdmissionMode Mode { get; }
        public ClientRestoreDescriptor RestoreDescriptor { get; }
        public LogicalPeerId Peer { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public LeaseBinding LeaseBinding { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public string WorldFenceId { get; }
        public SnapshotTransferIdentity SnapshotTransfer { get; }
        public AppliedSimulationReceipt InitialReceipt { get; }
        public JournalPrefixCommitment InitialPrefix { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public SessionCapacities Capacities { get; }
        public ReadyCommitToken ReadyToken { get; }
        public SessionControlDiscriminant Discriminant
            => SessionControlDiscriminant.Admission;

        public ClientAdmission(
            AdmissionMode mode,
            ClientRestoreDescriptor restoreDescriptor,
            LogicalPeerId peer,
            CanonicalEpochGeneration canonicalGeneration,
            PeerLeaseRevision leaseRevision,
            LeaseBinding leaseBinding,
            ReadyHandoffBinding readyBinding,
            string worldFenceId,
            SnapshotTransferIdentity snapshotTransfer,
            AppliedSimulationReceipt initialReceipt,
            JournalPrefixCommitment initialPrefix,
            JournalPrefixCommitment tailReplayTarget,
            SessionCapacities capacities,
            ReadyCommitToken readyToken)
        {
            if (!Enum.IsDefined(typeof(AdmissionMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));
            RestoreDescriptor = restoreDescriptor
                ?? throw new ArgumentNullException(nameof(restoreDescriptor));
            if (RestoreDescriptor.Mode != mode)
                throw new ArgumentException(
                    "Admission mode must equal the restore descriptor mode.",
                    nameof(restoreDescriptor));
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseBinding = leaseBinding ?? throw new ArgumentNullException(nameof(leaseBinding));
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            WorldFenceId = SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
            InitialReceipt = initialReceipt ?? throw new ArgumentNullException(nameof(initialReceipt));
            InitialPrefix = initialPrefix ?? throw new ArgumentNullException(nameof(initialPrefix));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            Capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
            ReadyToken = readyToken ?? throw new ArgumentNullException(nameof(readyToken));
            if (!Peer.Equals(InitialReceipt.Peer)
                || InitialReceipt.CanonicalGeneration != canonicalGeneration
                || InitialPrefix.CanonicalGeneration != canonicalGeneration
                || SnapshotTransfer.Manifest.CanonicalGeneration != canonicalGeneration
                || !ReadyBinding.LeaseBinding.Equals(LeaseBinding)
                || ReadyBinding.LeaseRevision != leaseRevision
                || !InitialPrefix.Equals(InitialReceipt.RequiredJournalCommitment))
                throw new ArgumentException(
                    "Admission must retain one exact peer, epoch, manifest, receipt, and prefix lineage.");
            ValidateTailReplayTarget(InitialPrefix, TailReplayTarget);
            CanonicalGeneration = canonicalGeneration;
            LeaseRevision = leaseRevision;
            Mode = mode;
            ValidateRestoreDescriptor();
        }

        private void ValidateRestoreDescriptor()
        {
            ClientAppliedCheckpointIdentity identity =
                RestoreDescriptor.ExpectedCheckpointIdentity;
            SnapshotManifestIdentity manifest = SnapshotTransfer.Manifest;
            if (!identity.Peer.Equals(Peer)
                || identity.CanonicalGeneration != CanonicalGeneration
                || !string.Equals(identity.SnapshotId, manifest.SnapshotId,
                    StringComparison.Ordinal)
                || !identity.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                || !identity.RegistryFingerprint.Equals(
                    manifest.ExecutionRegistryFingerprint)
                || !identity.SnapshotCommitment.Equals(manifest.PrefixAnchor.PrefixCommitment)
                || !RestoreDescriptor.TailReplayTarget.Equals(TailReplayTarget))
                throw new ArgumentException(
                    "Admission restore descriptor diverges from the admission identity.",
                    nameof(RestoreDescriptor));
            bool coldSnapshot = RestoreDescriptor.SourceKind
                    == ClientRestoreSourceKind.AdmissionSnapshot
                && RestoreDescriptor.ExecutionKind
                    == ClientRestoreExecutionKind.ColdNativeSnapshot;
            if (coldSnapshot
                && (InitialReceipt.CompletedTick != manifest.PrefixAnchor.CutTick
                    || InitialReceipt.LastExecutedSequence
                        != manifest.PrefixAnchor.CutSequence
                    || !InitialReceipt.RequiredJournalCommitment.Equals(
                        manifest.PrefixAnchor.PrefixCommitment)
                    || !InitialPrefix.Equals(manifest.PrefixAnchor.PrefixCommitment)))
                throw new ArgumentException(
                    "Fresh admission must identify the exact snapshot cut.",
                    nameof(InitialReceipt));
        }

        private static void ValidateTailReplayTarget(
            JournalPrefixCommitment initialPrefix,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (tailReplayTarget.CanonicalGeneration != initialPrefix.CanonicalGeneration
                || tailReplayTarget.FrameOrdinal < initialPrefix.FrameOrdinal
                || tailReplayTarget.LastPublishedCommandSequence
                    < initialPrefix.LastPublishedCommandSequence)
                throw new ArgumentException(
                    "Tail replay target must not precede the exact initial prefix.",
                    nameof(tailReplayTarget));
            if (tailReplayTarget.FrameOrdinal == initialPrefix.FrameOrdinal
                && !tailReplayTarget.Equals(initialPrefix))
                throw new ArgumentException(
                    "A same-ordinal tail replay target must equal the exact initial prefix.",
                    nameof(tailReplayTarget));
        }
    }

    public sealed class ClientAdmissionRefusal : ISessionControlMessage
    {
        // These exact wire reasons are the only refusal outcomes eligible for
        // bounded retry. Free-form diagnostics, passwords and version errors
        // must never become retryable through a substring match.
        public const string CommonReloadBusyReason =
            "The host's common snapshot reload is busy or unavailable. "
            + "Wait for the previous connection to close and retry; "
            + "other active players may need to leave before a shared reload can begin.";
        public const string SnapshotRecutBusyReason =
            "The host could not prepare a common world snapshot for this join. Please wait and retry.";

        public static bool IsTransientReason(string reason)
            => string.Equals(reason, CommonReloadBusyReason, StringComparison.Ordinal)
                || string.Equals(reason, SnapshotRecutBusyReason, StringComparison.Ordinal);

        public string Reason { get; }
        public SessionControlDiscriminant Discriminant
            => SessionControlDiscriminant.Refusal;

        public ClientAdmissionRefusal(string reason)
            => Reason = SessionControlValues.RequireIdentity(reason, nameof(reason));
    }

    /// <summary>
    /// The authority's refusal of one proposal, addressed to the peer that
    /// submitted it.
    /// </summary>
    /// <remarks>
    /// It names the proposal and the submitter's own causal key, so a client
    /// can tie the answer to the action its player took, and it carries the
    /// authority's reason verbatim -- the host does not get to substitute a
    /// friendlier one, because the reason is the entire value of the message.
    ///
    /// Diagnostic, not authoritative: nothing in the simulation depends on it
    /// arriving. A client that never receives one is exactly as correct as one
    /// that does, only less informed.
    /// </remarks>
    public sealed class AuthorityProposalRefusal : ISessionControlMessage
    {
        /// <summary>The frozen proposal registration that was refused.</summary>
        public string ProposalId { get; }

        /// <summary>The submitter's own key for the action it proposed.</summary>
        public string CausalKey { get; }

        /// <summary>The authority's reason, as the authority stated it.</summary>
        public string Reason { get; }

        public SessionControlDiscriminant Discriminant
            => SessionControlDiscriminant.ProposalRefusal;

        public AuthorityProposalRefusal(
            string proposalId,
            string causalKey,
            string reason)
        {
            ProposalId = SessionControlValues.RequireIdentity(
                proposalId, nameof(proposalId));
            CausalKey = SessionControlValues.RequireIdentity(
                causalKey, nameof(causalKey));
            Reason = SessionControlValues.RequireIdentity(
                reason, nameof(reason));
        }
    }

    /// <summary>
    /// One live client's pace, as the host needs it to decide whether the
    /// session may advance.
    /// </summary>
    /// <remarks>
    /// Both fields are integral: this is control-plane data that never reaches
    /// the simulation, but a canonical codec has no business carrying floats.
    /// </remarks>
    public sealed class ClientProgressReport : ISessionControlMessage
    {
        /// <summary>The peer this report is about.</summary>
        public LogicalPeerId Peer { get; }

        /// <summary>
        /// How many authority ticks this client has received but not yet
        /// applied.
        /// </summary>
        public long TicksBehind { get; }

        /// <summary>
        /// This client's recent average frame time. The host runs the session
        /// at the slowest peer's, so a peer that cannot render at 60fps slows
        /// everyone rather than being dropped.
        /// </summary>
        public long FrameTimeMicroseconds { get; }

        public SessionControlDiscriminant Discriminant
            => SessionControlDiscriminant.Progress;

        public ClientProgressReport(
            LogicalPeerId peer,
            long ticksBehind,
            long frameTimeMicroseconds)
        {
            if (peer == null) throw new ArgumentNullException(nameof(peer));
            if (ticksBehind < 0)
                throw new ArgumentOutOfRangeException(nameof(ticksBehind));
            if (frameTimeMicroseconds < 0
                || frameTimeMicroseconds > MaximumFrameTimeMicroseconds)
                throw new ArgumentOutOfRangeException(
                    nameof(frameTimeMicroseconds));
            Peer = peer;
            TicksBehind = ticksBehind;
            FrameTimeMicroseconds = frameTimeMicroseconds;
        }

        /// <summary>Ten seconds; anything longer is a hang, not a frame.</summary>
        public const long MaximumFrameTimeMicroseconds = 10_000_000;
    }

    internal static class SessionControlValues
    {
        internal const int MaximumIdentityBytes = 1024;
        internal const int MaximumControlBytes = 262144;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static string RequireIdentity(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value) || Utf8.GetByteCount(value) > MaximumIdentityBytes)
                throw new ArgumentException("A bounded  session identity is required.", parameterName);
            foreach (char character in value)
                if (char.IsControl(character))
                    throw new ArgumentException("A  session identity cannot contain controls.", parameterName);
            return value;
        }

        internal static int RequireCapacity(int value, string parameterName)
        {
            if (value <= 0 || value > MaximumControlBytes)
                throw new ArgumentOutOfRangeException(parameterName);
            return value;
        }
    }
}
