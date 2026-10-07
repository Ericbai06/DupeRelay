using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class TrustedTransportBinding
    {
        public TrustedTransportIdentity Source { get; }
        public ConnectionBinding Connection { get; }
        public LeaseBinding LeaseBinding { get; }

        public TrustedTransportBinding(
            TrustedTransportIdentity source,
            ConnectionBinding connection)
            : this(
                source,
                connection,
                LeaseBinding.FromTrustedConnection(connection))
        {
        }

        public TrustedTransportBinding(
            TrustedTransportIdentity source,
            ConnectionBinding connection,
            LeaseBinding leaseBinding)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
            LeaseBinding = leaseBinding
                ?? throw new ArgumentNullException(nameof(leaseBinding));
            if (Source.ConnectionGeneration <= 0
                || Connection.ConnectionGeneration.Value != Source.ConnectionGeneration
                || !string.Equals(
                    Connection.AuthenticatedSenderId,
                    Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Trusted  transport binding must retain the exact connection generation.",
                    nameof(connection));
            }
        }
    }

    public sealed class AuthenticatedTransportConnection
    {
        public TrustedTransportIdentity Identity { get; }
        public ConnectionBinding Binding { get; }
        public LeaseBinding LeaseBinding { get; }
        public object Connection { get; }

        public AuthenticatedTransportConnection(
            TrustedTransportIdentity identity,
            ConnectionBinding binding,
            object connection)
            : this(
                identity,
                binding,
                LeaseBinding.FromTrustedConnection(binding),
                connection)
        {
        }

        public AuthenticatedTransportConnection(
            TrustedTransportIdentity identity,
            ConnectionBinding binding,
            LeaseBinding leaseBinding,
            object connection)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            LeaseBinding = leaseBinding
                ?? throw new ArgumentNullException(nameof(leaseBinding));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
            if (Binding.ConnectionGeneration.Value != Identity.ConnectionGeneration)
            {
                throw new ArgumentException(
                    "Authenticated  connection must retain the exact transport generation.",
                    nameof(binding));
            }
            if (!string.Equals(
                    Binding.AuthenticatedSenderId,
                    Identity.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Authenticated  connection must retain the exact sender identity.",
                    nameof(binding));
            }
        }
    }

    public interface IAuthenticatedTransportDirectory
    {
        bool TryResolveClientHost(
            out AuthenticatedTransportConnection host);

        bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out AuthenticatedTransportConnection peer);

        bool TryResolveHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            out AuthenticatedTransportConnection connection);

        bool TryResolveHostPeer(
            AuthorityPeerTarget target,
            out AuthenticatedTransportConnection connection);
    }

    public interface ITrustedTransportBindingResolver
    {
        bool TryResolveClientHost(
            TrustedTransportIdentity source,
            out TrustedTransportBinding binding);

        bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out TrustedTransportBinding binding);
    }

    public interface ISessionHandshakeTransportPort
    {
        bool TrySendHello(ImmutablePayload canonicalHelloBytes);

        /// <summary>
        /// Advisory pace report; losing one costs accuracy, not correctness.
        /// </summary>
        bool TrySendProgress(ImmutablePayload canonicalProgressBytes);
    }

    public interface IHostSessionControlTransportPort
    {
        bool TrySendAdmission(
            TrustedTransportBinding peer,
            ImmutablePayload canonicalAdmissionBytes);

        /// <summary>
        /// Answers a peer the host will not admit. Carries no admission
        /// identity, so unlike <see cref="TrySendAdmission"/> it validates only
        /// that the bytes reach the peer that asked.
        /// </summary>
        bool TrySendRefusal(
            TrustedTransportBinding peer,
            ImmutablePayload canonicalRefusalBytes);
    }

    public enum SessionAdmissionDisposition
    {
        Accepted = 1,
        Rejected = 2,
        Terminal = 3
    }

    public sealed class HostAdmissionResult
    {
        public SessionAdmissionDisposition Disposition { get; }
        public ClientAdmission Admission { get; }
        public string Detail { get; }

        private HostAdmissionResult(
            SessionAdmissionDisposition disposition,
            ClientAdmission admission,
            string detail)
        {
            if (!Enum.IsDefined(typeof(SessionAdmissionDisposition), disposition))
                throw new ArgumentOutOfRangeException(nameof(disposition));
            if ((disposition == SessionAdmissionDisposition.Accepted)
                != (admission != null))
            {
                throw new ArgumentException(
                    "Only an accepted  admission can carry admission material.",
                    nameof(admission));
            }
            if (string.IsNullOrWhiteSpace(detail))
                throw new ArgumentException("admission detail is required.", nameof(detail));
            Disposition = disposition;
            Admission = admission;
            Detail = detail;
        }

        public static HostAdmissionResult Accepted(ClientAdmission admission)
            => new HostAdmissionResult(
                SessionAdmissionDisposition.Accepted,
                admission ?? throw new ArgumentNullException(nameof(admission)),
                "accepted");

        public static HostAdmissionResult Rejected(string detail)
            => new HostAdmissionResult(
                SessionAdmissionDisposition.Rejected,
                null,
                detail);

        public static HostAdmissionResult Terminal(string detail)
            => new HostAdmissionResult(
                SessionAdmissionDisposition.Terminal,
                null,
                detail);
    }

    public interface IDeferredHostAdmissionPort
    {
        string ValidateHelloForDeferral(ClientHello hello, TrustedTransportBinding source);
        bool ShouldDeferHello();
        void OnDeferredHellosDrained();
    }

    public interface IHostSharedAdmissionBarrier
    {
        bool ShouldDeferSharedAdmission();
        void ClearSharedAdmissionWait();
    }

    public interface IHostSessionAdmissionPort
    {
        HostAdmissionResult AdmitHello(
            ClientHello hello,
            TrustedTransportBinding source);

        /// <summary>
        /// Opens the Ready handoff for a peer that has just been admitted.
        /// </summary>
        bool TryPrepareReady(ClientAdmission admission);

        /// <summary>
        /// Re-cuts the served snapshot onto the host's current execution point,
        /// if it has moved since the last cut.
        /// </summary>
        bool TryRefreshSnapshotForAdmission();

        /// <summary>
        /// Takes a canonical join point on the artifact this admission was
        /// served, if this is a moment to take one.
        /// </summary>
        /// <remarks>
        /// After the admission, not before: the joiner's lease has to exist so
        /// the host is already holding its ticks for it, and the artifact the
        /// join point names has to be the one the joiner was actually served.
        ///
        /// False prevents publication of admission and snapshot bytes. The
        /// caller retires the reserved loading lease and reports the reason,
        /// so no client loads independently of the common host reload.
        /// </remarks>
        bool TryTakeJoinPointForAdmission();

        /// <summary>
        /// Records a live client's own report of how far behind it is.
        /// </summary>
        /// <remarks>
        /// Advisory only: it never fails a session, and a host with no reports
        /// runs exactly as it did before. It exists so the host can refuse to
        /// outrun a peer it would otherwise disconnect.
        /// </remarks>
        void RecordPeerProgress(ClientProgressReport progress);

        /// <summary>
        /// Retires a peer whose carrier the transport has just lost.
        /// </summary>
        /// <remarks>
        /// The host has no other way to learn a peer is gone: a carrier drop
        /// only unregistered the connection, and everything keyed on the peer
        /// -- its authority lease, its accepted-commitment map, its pace report
        /// -- stayed behind for the rest of the session.
        /// </remarks>
        void RetirePeer(LogicalPeerId peer);
    }

    /// <summary>
    /// Captures and publishes a replacement canonical artifact.
    /// </summary>
    /// <summary>
    /// Takes the canonical join point every peer round-trips the served
    /// artifact at.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="IHostCanonicalSnapshotRefreshSource"/> even
    /// though the same object answers both, because they are different
    /// decisions: the refresh re-points the served artifact at the moment the
    /// host is in, and this one asks every peer including the host to load it.
    /// </remarks>
    public interface IHostCanonicalJoinPointSource
    {
        bool TryTakeHostJoinPoint();
    }

    public interface IHostCanonicalSnapshotRefreshSource
    {
        bool TryCaptureAndPublishRefreshed(
            CanonicalSnapshotCaptureRequest request,
            out SealedCanonicalArtifact artifact);
    }

    /// <summary>
    /// Reads the journal frames a joiner must replay to get from its snapshot's
    /// prefix anchor to the host's head.
    /// </summary>
    public interface IHostJournalBacklogSource
    {
        bool TryReadBacklogAfterAnchor(
            CommandPrefixAnchor anchor,
            out IReadOnlyList<ImmutablePayload> frames);
    }
}
