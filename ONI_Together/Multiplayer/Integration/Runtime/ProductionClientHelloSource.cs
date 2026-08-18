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

        /// <summary>
        /// Builds the hello for one join, including the proof of the password
        /// that join was given.
        /// </summary>
        /// <remarks>
        /// The password arrives as an argument rather than from a field: this
        /// source is built once at boot and every join reuses it, so a password
        /// held here would be the previous join's.
        /// </remarks>
        public ClientHello Create(LobbySessionPassword lobbyPassword)
            => new ClientHello(
                _protocolVersion,
                _gameBuildId,
                _proposalFingerprint,
                _executionFingerprint,
                _frozenManifest,
                (lobbyPassword
                    ?? throw new ArgumentNullException(nameof(lobbyPassword)))
                    .CreateProof(_frozenManifest.Digest));
    }
}
