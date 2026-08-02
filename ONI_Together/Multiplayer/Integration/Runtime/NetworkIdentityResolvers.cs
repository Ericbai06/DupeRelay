using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public interface IClientLeaseBindingSink
    {
        void Bind(ClientSessionStart start);
        void Reset();
    }

    public sealed class NetworkProposalIdentityResolver
        : ITrustedProposalIdentityResolver, ILocalProposalIdentitySource
    {
        private readonly IP13AuthenticatedTransportDirectory _connections;
        private readonly P13LocalAuthorityIdentitySlot _localAuthority;

        public NetworkProposalIdentityResolver(
            IP13AuthenticatedTransportDirectory connections,
            P13LocalAuthorityIdentitySlot localAuthority)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _localAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
        }

        public bool TryResolve(
            TrustedTransportIdentity source,
            out TrustedProposalIdentity identity)
        {
            identity = null;
            if (source == null || source.AuthenticatedSenderId == 0
                || source.SenderIsHost || source.ConnectionGeneration <= 0)
                return false;
            if (!_connections.TryResolveHostPeer(
                    source,
                    out P13AuthenticatedTransportConnection peer))
                return false;
            identity = Create(peer.Binding);
            return true;
        }

        public TrustedProposalIdentity Capture()
            => _localAuthority.Capture();

        private static TrustedProposalIdentity Create(ConnectionBinding binding)
            => new TrustedProposalIdentity(
                new LogicalPeerId(binding.AuthenticatedSenderId),
                binding);
    }

    public sealed class NetworkAuthorityBindingResolver
        : ITrustedAuthorityBindingResolver, IClientLeaseBindingSink
    {
        private readonly object _gate = new object();
        private readonly IP13AuthenticatedTransportDirectory _connections;
        private ClientSessionStart _start;

        public NetworkAuthorityBindingResolver(
            IP13AuthenticatedTransportDirectory connections)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
        }

        public void Bind(ClientSessionStart start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            lock (_gate)
            {
                if (_start != null) throw new InvalidOperationException("A client authority lease is already bound.");
                _start = start;
            }
        }

        public void Reset()
        {
            lock (_gate) _start = null;
        }

        public bool TryResolve(
            TrustedTransportIdentity source,
            CanonicalAuthorityEnvelope envelope,
            out AuthorityReceiveBinding binding)
        {
            lock (_gate)
            {
                binding = null;
                if (_start == null || source == null || envelope == null
                    || !source.SenderIsHost
                    || !_connections.TryResolveClientHost(
                        out P13AuthenticatedTransportConnection host))
                    return false;
                var lease = _start.Epoch.Lease;
                if (!Matches(source, host.Identity)
                    || !host.Binding.Equals(lease.Connection)
                    || envelope.CanonicalGeneration
                        != _start.Epoch.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration)
                    return false;
                binding = new AuthorityReceiveBinding(
                    lease.Connection,
                    lease.CapabilityId);
                return true;
            }
        }

        public bool TryResolveReady(
            TrustedTransportIdentity source,
            out AuthorityReceiveBinding binding)
        {
            lock (_gate)
            {
                binding = null;
                if (_start == null || source == null || !source.SenderIsHost
                    || !_connections.TryResolveClientHost(
                        out P13AuthenticatedTransportConnection host))
                    return false;
                var lease = _start.Epoch.Lease;
                if (!Matches(source, host.Identity)
                    || !host.Binding.Equals(lease.Connection))
                    return false;
                binding = new AuthorityReceiveBinding(
                    lease.Connection,
                    lease.CapabilityId);
                return true;
            }
        }

        private static bool Matches(
            TrustedTransportIdentity source,
            TrustedTransportIdentity registered)
        {
            return source != null
                && registered != null
                && source.AuthenticatedSenderId
                    == registered.AuthenticatedSenderId
                && source.SenderIsHost == registered.SenderIsHost
                && source.ConnectionGeneration
                    == registered.ConnectionGeneration
                && source.SessionEpoch == registered.SessionEpoch;
        }
    }

    public sealed class P13LocalAuthorityIdentitySlot
        : ILocalProposalIdentitySource
    {
        private readonly object _gate = new object();
        private TrustedProposalIdentity _identity;

        public void Bind(TrustedProposalIdentity identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                if (_identity != null)
                    throw new InvalidOperationException(
                        "A local P13 authority identity is already bound.");
                _identity = identity;
            }
        }

        public void Reset()
        {
            lock (_gate) _identity = null;
        }

        public TrustedProposalIdentity Capture()
        {
            lock (_gate)
            {
                return _identity ?? throw new InvalidOperationException(
                    "No local P13 authority identity is bound.");
            }
        }
    }

}
