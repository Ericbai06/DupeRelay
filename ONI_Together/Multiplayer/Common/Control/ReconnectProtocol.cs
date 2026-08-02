using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Control
{
    public sealed class ReconnectCredentialProof : IEquatable<ReconnectCredentialProof>
    {
        public const int MaximumOpaqueProofBytes = 1024;
        public ImmutablePayload OpaqueProof { get; }

        public ReconnectCredentialProof(ImmutablePayload opaqueProof)
        {
            if (opaqueProof == null || opaqueProof.Length == 0
                || opaqueProof.Length > MaximumOpaqueProofBytes)
                throw new ArgumentException(
                    "A bounded opaque reconnect proof is required.", nameof(opaqueProof));
            OpaqueProof = new ImmutablePayload(opaqueProof.ToArray());
        }

        public bool Equals(ReconnectCredentialProof other)
            => other != null && OpaqueProof.Equals(other.OpaqueProof);
        public override bool Equals(object obj) => Equals(obj as ReconnectCredentialProof);
        public override int GetHashCode() => OpaqueProof.GetHashCode();
    }

    public sealed class ReconnectCredentialVerifier : IEquatable<ReconnectCredentialVerifier>
    {
        public ImmutableDigest VerifierDigest { get; }

        public ReconnectCredentialVerifier(ImmutableDigest verifierDigest)
            => VerifierDigest = verifierDigest
                ?? throw new ArgumentNullException(nameof(verifierDigest));

        public bool Equals(ReconnectCredentialVerifier other)
            => other != null && VerifierDigest.Equals(other.VerifierDigest);
        public override bool Equals(object obj) => Equals(obj as ReconnectCredentialVerifier);
        public override int GetHashCode() => VerifierDigest.GetHashCode();
    }

    public sealed class ReconnectCredentialLineage : IEquatable<ReconnectCredentialLineage>
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ImmutableDigest LineageDigest { get; }

        public ReconnectCredentialLineage(
            CanonicalEpochGeneration canonicalGeneration,
            PeerLeaseRevision leaseRevision,
            ImmutableDigest lineageDigest)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            CanonicalGeneration = canonicalGeneration;
            LeaseRevision = leaseRevision;
            LineageDigest = lineageDigest ?? throw new ArgumentNullException(nameof(lineageDigest));
        }

        public bool Equals(ReconnectCredentialLineage other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && LeaseRevision == other.LeaseRevision
                && LineageDigest.Equals(other.LineageDigest);
        public override bool Equals(object obj) => Equals(obj as ReconnectCredentialLineage);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ LeaseRevision.GetHashCode();
                return hash * 397 ^ LineageDigest.GetHashCode();
            }
        }
    }

    public sealed class ReconnectClaim
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding PreviousBinding { get; }
        public ConnectionBinding ReplacementBinding { get; }
        public ReconnectCredentialProof CredentialProof { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }

        public ReconnectClaim(
            LogicalPeerId peer,
            ConnectionBinding previousBinding,
            ConnectionBinding replacementBinding,
            ReconnectCredentialProof credentialProof,
            ReconnectCredentialLineage credentialLineage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            PreviousBinding = previousBinding
                ?? throw new ArgumentNullException(nameof(previousBinding));
            ReplacementBinding = replacementBinding
                ?? throw new ArgumentNullException(nameof(replacementBinding));
            if (PreviousBinding.Equals(ReplacementBinding))
                throw new ArgumentException(
                    "Reconnect replacement binding must differ from the prior binding.",
                    nameof(replacementBinding));
            CredentialProof = credentialProof
                ?? throw new ArgumentNullException(nameof(credentialProof));
            CredentialLineage = credentialLineage
                ?? throw new ArgumentNullException(nameof(credentialLineage));
        }
    }
}
