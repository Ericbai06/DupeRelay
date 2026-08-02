using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class P13TrustedTransportBinding
    {
        public TrustedTransportIdentity Source { get; }
        public ConnectionBinding Connection { get; }

        public P13TrustedTransportBinding(
            TrustedTransportIdentity source,
            ConnectionBinding connection)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
            if (Source.ConnectionGeneration <= 0
                || Connection.ConnectionGeneration.Value != Source.ConnectionGeneration
                || !string.Equals(
                    Connection.AuthenticatedSenderId,
                    Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Trusted P13 transport binding must retain the exact connection generation.",
                    nameof(connection));
            }
        }
    }

    public sealed class P13AuthenticatedTransportConnection
    {
        public TrustedTransportIdentity Identity { get; }
        public ConnectionBinding Binding { get; }
        public object Connection { get; }

        public P13AuthenticatedTransportConnection(
            TrustedTransportIdentity identity,
            ConnectionBinding binding,
            object connection)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
            if (Binding.ConnectionGeneration.Value != Identity.ConnectionGeneration)
            {
                throw new ArgumentException(
                    "Authenticated P13 connection must retain the exact transport generation.",
                    nameof(binding));
            }
            if (!string.Equals(
                    Binding.AuthenticatedSenderId,
                    Identity.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Authenticated P13 connection must retain the exact sender identity.",
                    nameof(binding));
            }
        }
    }

    public interface IP13AuthenticatedTransportDirectory
    {
        bool TryResolveClientHost(
            out P13AuthenticatedTransportConnection host);

        bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out P13AuthenticatedTransportConnection peer);

        bool TryResolveHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            out P13AuthenticatedTransportConnection connection);

        bool TryResolveHostPeer(
            AuthorityPeerTarget target,
            out P13AuthenticatedTransportConnection connection);
    }

    public interface IP13TrustedTransportBindingResolver
    {
        bool TryResolveClientHost(
            TrustedTransportIdentity source,
            out P13TrustedTransportBinding binding);

        bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out P13TrustedTransportBinding binding);
    }

    public interface IP13SessionHandshakeTransportPort
    {
        bool TrySendHello(ImmutablePayload canonicalHelloBytes);
        bool TrySendReconnect(ImmutablePayload canonicalReconnectBytes);
    }

    public interface IP13HostSessionControlTransportPort
    {
        bool TrySendAdmission(
            P13TrustedTransportBinding peer,
            ImmutablePayload canonicalAdmissionBytes);
    }

    public enum P13SessionAdmissionDisposition
    {
        Accepted = 1,
        Rejected = 2,
        Terminal = 3
    }

    public sealed class P13HostAdmissionResult
    {
        public P13SessionAdmissionDisposition Disposition { get; }
        public P13ClientAdmission Admission { get; }
        public string Detail { get; }

        private P13HostAdmissionResult(
            P13SessionAdmissionDisposition disposition,
            P13ClientAdmission admission,
            string detail)
        {
            if (!Enum.IsDefined(typeof(P13SessionAdmissionDisposition), disposition))
                throw new ArgumentOutOfRangeException(nameof(disposition));
            if ((disposition == P13SessionAdmissionDisposition.Accepted)
                != (admission != null))
            {
                throw new ArgumentException(
                    "Only an accepted P13 admission can carry admission material.",
                    nameof(admission));
            }
            if (string.IsNullOrWhiteSpace(detail))
                throw new ArgumentException("P13 admission detail is required.", nameof(detail));
            Disposition = disposition;
            Admission = admission;
            Detail = detail;
        }

        public static P13HostAdmissionResult Accepted(P13ClientAdmission admission)
            => new P13HostAdmissionResult(
                P13SessionAdmissionDisposition.Accepted,
                admission ?? throw new ArgumentNullException(nameof(admission)),
                "accepted");

        public static P13HostAdmissionResult Rejected(string detail)
            => new P13HostAdmissionResult(
                P13SessionAdmissionDisposition.Rejected,
                null,
                detail);

        public static P13HostAdmissionResult Terminal(string detail)
            => new P13HostAdmissionResult(
                P13SessionAdmissionDisposition.Terminal,
                null,
                detail);
    }

    public interface IP13HostSessionAdmissionPort
    {
        P13HostAdmissionResult AdmitHello(
            P13ClientHello hello,
            P13TrustedTransportBinding source);

        P13HostAdmissionResult AdmitReconnect(
            P13ClientReconnect reconnect,
            P13TrustedTransportBinding source);
    }
}
