using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface IP13SessionAdmissionPort
    {
        P13ClientAdmission Admit(
            P13ClientHello hello,
            TrustedTransportIdentity transport);

        P13ClientAdmission Reconnect(
            P13ClientReconnect reconnect,
            TrustedTransportIdentity transport);
    }

    public interface IP13TrustedTransportBindingResolver
    {
        bool TryResolve(
            TrustedTransportIdentity transport,
            out ConnectionBinding binding);
    }

    public interface IP13PeerAdmissionMaterialSource
    {
        bool TryIssueInitial(
            P13InitialPeerAdmissionRequest request,
            out P13PeerAdmissionMaterial material);

        bool TryIssueReconnect(
            P13ReconnectPeerAdmissionRequest request,
            out P13PeerAdmissionMaterial material);
    }

    public interface IP13AdmissionReadyTokenIssuer
    {
        ReadyCommitToken Issue(P13AdmissionReadyTokenRequest request);
    }

    public interface IP13AuthorityAdmissionMaterialIssuer
        : IP13PeerAdmissionMaterialSource,
          IP13AdmissionReadyTokenIssuer,
          IReconnectCredentialAuthority,
          IReadyCommitTokenIssuer
    {
    }

    public interface IP13SnapshotTransferVerifier
    {
        bool IsExactTransfer(
            CanonicalSnapshot snapshot,
            P13SnapshotTransferIdentity transfer);
    }

    public interface IP13SnapshotTransferIdentitySource
        : IP13SnapshotTransferVerifier
    {
        P13SnapshotTransferIdentity CreateExactTransfer(
            P13SealedCanonicalArtifact artifact);
    }

    public sealed class P13SessionAdmissionPorts
    {
        public P13FrozenManifest FrozenManifest { get; }
        public P13SessionCapacities Capacities { get; }
        public IP13TrustedTransportBindingResolver TrustedBindings { get; }
        public IP13AuthorityAdmissionMaterialIssuer Issuer { get; }
        public IP13SnapshotTransferVerifier SnapshotTransfers { get; }

        public P13SessionAdmissionPorts(
            P13FrozenManifest frozenManifest,
            P13SessionCapacities capacities,
            IP13TrustedTransportBindingResolver trustedBindings,
            IP13AuthorityAdmissionMaterialIssuer issuer,
            IP13SnapshotTransferVerifier snapshotTransfers)
        {
            FrozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
            Capacities = capacities
                ?? throw new ArgumentNullException(nameof(capacities));
            TrustedBindings = trustedBindings
                ?? throw new ArgumentNullException(nameof(trustedBindings));
            Issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            if (!ReferenceEquals(Issuer, SnapshotTransfers))
            {
                throw new ArgumentException(
                    "P13 admission issuer and snapshot verifier must be one instance.",
                    nameof(snapshotTransfers));
            }
        }
    }

    public sealed class P13AdmissionAuthorityState
    {
        public CanonicalSnapshot Snapshot { get; }
        public JournalPrefixCommitment JournalHead { get; }

        public P13AdmissionAuthorityState(
            CanonicalSnapshot snapshot,
            JournalPrefixCommitment journalHead)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            JournalHead = journalHead
                ?? throw new ArgumentNullException(nameof(journalHead));
            CommandPrefixAnchor anchor = snapshot.Manifest.PrefixAnchor;
            if (JournalHead.CanonicalGeneration != anchor.CanonicalGeneration
                || JournalHead.FrameOrdinal < anchor.MarkerOrdinal
                || JournalHead.LastPublishedCommandSequence < anchor.CutSequence)
            {
                throw new ArgumentException(
                    "Admission authority state does not cover its canonical snapshot.");
            }
        }
    }

    public sealed class P13InitialPeerAdmissionRequest
    {
        public P13ClientHello Hello { get; }
        public ConnectionBinding Binding { get; }
        public P13AdmissionAuthorityState Authority { get; }

        public P13InitialPeerAdmissionRequest(
            P13ClientHello hello,
            ConnectionBinding binding,
            P13AdmissionAuthorityState authority)
        {
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
        }
    }

    public sealed class P13ReconnectPeerAdmissionRequest
    {
        public P13ClientReconnect Reconnect { get; }
        public HostPeerAuthorityLease ReplacementLease { get; }
        public P13AdmissionAuthorityState Authority { get; }

        public P13ReconnectPeerAdmissionRequest(
            P13ClientReconnect reconnect,
            HostPeerAuthorityLease replacementLease,
            P13AdmissionAuthorityState authority)
        {
            Reconnect = reconnect ?? throw new ArgumentNullException(nameof(reconnect));
            ReplacementLease = replacementLease
                ?? throw new ArgumentNullException(nameof(replacementLease));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
        }
    }

    public sealed class P13PeerAdmissionMaterial
    {
        public LogicalPeerId Peer { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public string WorldFenceId { get; }
        public ReconnectCredentialVerifier CredentialVerifier { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public P13SnapshotTransferIdentity SnapshotTransfer { get; }

        public P13PeerAdmissionMaterial(
            LogicalPeerId peer,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding,
            string worldFenceId,
            ReconnectCredentialVerifier credentialVerifier,
            ReconnectCredentialLineage credentialLineage,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt,
            P13SnapshotTransferIdentity snapshotTransfer)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            WorldFenceId = P13SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
            CredentialVerifier = credentialVerifier
                ?? throw new ArgumentNullException(nameof(credentialVerifier));
            CredentialLineage = credentialLineage
                ?? throw new ArgumentNullException(nameof(credentialLineage));
            TailAccepted = tailAccepted
                ?? throw new ArgumentNullException(nameof(tailAccepted));
            AppliedReceipt = appliedReceipt
                ?? throw new ArgumentNullException(nameof(appliedReceipt));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
        }
    }

    public sealed class P13AdmissionReadyTokenRequest
    {
        public P13PeerAdmissionMaterial Material { get; }

        public P13AdmissionReadyTokenRequest(P13PeerAdmissionMaterial material)
        {
            Material = material ?? throw new ArgumentNullException(nameof(material));
        }
    }
}
