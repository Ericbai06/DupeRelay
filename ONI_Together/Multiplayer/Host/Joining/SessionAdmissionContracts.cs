using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface ISessionAdmissionPort
    {
        ClientAdmission Admit(
            ClientHello hello,
            TrustedTransportIdentity transport);

        ClientAdmission Reconnect(
            ClientReconnect reconnect,
            TrustedTransportIdentity transport);
    }

    public interface ITrustedTransportBindingResolver
    {
        bool TryResolve(
            TrustedTransportIdentity transport,
            out ConnectionBinding binding);
    }

    public interface IPeerAdmissionMaterialSource
    {
        bool TryIssueInitial(
            InitialPeerAdmissionRequest request,
            out PeerAdmissionMaterial material);

        bool TryIssueReconnect(
            ReconnectPeerAdmissionRequest request,
            out PeerAdmissionMaterial material);
    }

    public interface IAdmissionReadyTokenIssuer
    {
        ReadyCommitToken Issue(AdmissionReadyTokenRequest request);
    }

    public interface IAuthorityAdmissionMaterialIssuer
        : IPeerAdmissionMaterialSource,
          IAdmissionReadyTokenIssuer,
          IReconnectCredentialAuthority,
          IReadyCommitTokenIssuer
    {
    }

    public interface ISnapshotTransferVerifier
    {
        bool IsExactTransfer(
            CanonicalSnapshot snapshot,
            SnapshotTransferIdentity transfer);
    }

    public interface ISnapshotTransferIdentitySource
        : ISnapshotTransferVerifier
    {
        SnapshotTransferIdentity CreateExactTransfer(
            SealedCanonicalArtifact artifact);
    }

    public sealed class SessionAdmissionPorts
    {
        public FrozenManifest FrozenManifest { get; }
        public SessionCapacities Capacities { get; }
        public ITrustedTransportBindingResolver TrustedBindings { get; }
        public IAuthorityAdmissionMaterialIssuer Issuer { get; }
        public ISnapshotTransferVerifier SnapshotTransfers { get; }

        public SessionAdmissionPorts(
            FrozenManifest frozenManifest,
            SessionCapacities capacities,
            ITrustedTransportBindingResolver trustedBindings,
            IAuthorityAdmissionMaterialIssuer issuer,
            ISnapshotTransferVerifier snapshotTransfers)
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
                    "admission issuer and snapshot verifier must be one instance.",
                    nameof(snapshotTransfers));
            }
        }
    }

    public sealed class AdmissionAuthorityState
    {
        public CanonicalSnapshot Snapshot { get; }
        public JournalPrefixCommitment JournalHead { get; }

        public AdmissionAuthorityState(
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

    public sealed class InitialPeerAdmissionRequest
    {
        public ClientHello Hello { get; }
        public ConnectionBinding Binding { get; }
        public AdmissionAuthorityState Authority { get; }

        public InitialPeerAdmissionRequest(
            ClientHello hello,
            ConnectionBinding binding,
            AdmissionAuthorityState authority)
        {
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
        }
    }

    public sealed class ReconnectPeerAdmissionRequest
    {
        public ClientReconnect Reconnect { get; }
        public HostPeerAuthorityLease ReplacementLease { get; }
        public AdmissionAuthorityState Authority { get; }

        public ReconnectPeerAdmissionRequest(
            ClientReconnect reconnect,
            HostPeerAuthorityLease replacementLease,
            AdmissionAuthorityState authority)
        {
            Reconnect = reconnect ?? throw new ArgumentNullException(nameof(reconnect));
            ReplacementLease = replacementLease
                ?? throw new ArgumentNullException(nameof(replacementLease));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
        }
    }

    public sealed class PeerAdmissionMaterial
    {
        public LogicalPeerId Peer { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public string WorldFenceId { get; }
        public ReconnectCredentialVerifier CredentialVerifier { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public SnapshotTransferIdentity SnapshotTransfer { get; }

        public PeerAdmissionMaterial(
            LogicalPeerId peer,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding,
            string worldFenceId,
            ReconnectCredentialVerifier credentialVerifier,
            ReconnectCredentialLineage credentialLineage,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt,
            SnapshotTransferIdentity snapshotTransfer)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            WorldFenceId = SessionControlValues.RequireIdentity(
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

    public sealed class AdmissionReadyTokenRequest
    {
        public PeerAdmissionMaterial Material { get; }

        public AdmissionReadyTokenRequest(PeerAdmissionMaterial material)
        {
            Material = material ?? throw new ArgumentNullException(nameof(material));
        }
    }
}
