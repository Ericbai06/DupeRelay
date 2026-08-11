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
        bool TrySendReconnect(ImmutablePayload canonicalReconnectBytes);
    }

    public interface IHostSessionControlTransportPort
    {
        bool TrySendAdmission(
            TrustedTransportBinding peer,
            ImmutablePayload canonicalAdmissionBytes);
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

    public interface IHostSessionAdmissionPort
    {
        HostAdmissionResult AdmitHello(
            ClientHello hello,
            TrustedTransportBinding source);

        HostAdmissionResult AdmitReconnect(
            ClientReconnect reconnect,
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
    }

    /// <summary>
    /// Captures and publishes a replacement canonical artifact.
    /// </summary>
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
