using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionClientHelloSource : IClientHelloSource
    {
        private readonly int _protocolVersion;
        private readonly string _gameBuildId;
        private readonly ProposalRegistryFingerprint _proposalFingerprint;
        private readonly SyncRegistryFingerprint _executionFingerprint;
        private readonly FrozenManifest _frozenManifest;

        internal ProductionClientHelloSource(
            int protocolVersion,
            string gameBuildId,
            ProposalRegistryFingerprint proposalFingerprint,
            SyncRegistryFingerprint executionFingerprint,
            FrozenManifest frozenManifest)
        {
            _protocolVersion = protocolVersion;
            _gameBuildId = gameBuildId
                ?? throw new ArgumentNullException(nameof(gameBuildId));
            _proposalFingerprint = proposalFingerprint
                ?? throw new ArgumentNullException(nameof(proposalFingerprint));
            _executionFingerprint = executionFingerprint
                ?? throw new ArgumentNullException(nameof(executionFingerprint));
            _frozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
        }

        public ClientHello Create()
            => new ClientHello(
                _protocolVersion,
                _gameBuildId,
                _proposalFingerprint,
                _executionFingerprint,
                _frozenManifest,
                new ReconnectCredentialProof(
                    new ImmutablePayload(Guid.NewGuid().ToByteArray())));
    }
}
