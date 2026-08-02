using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class RegistryFingerprintSnapshotContributor :
        IReadOnlyStateHashContributor
    {
        private const int SchemaVersion = 3;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;
        private readonly SyncPatchRegistry _patchRegistry;
        private readonly SyncRegistryFingerprint _plannerRegistryFingerprint;

        public string ContributorId => "registry.fingerprints/v3";

        public RegistryFingerprintSnapshotContributor(
            SyncRegistry executions,
            ProposalRegistry proposals,
            SyncPatchRegistry patchRegistry,
            SyncRegistryFingerprint plannerRegistryFingerprint)
        {
            _executions = executions ?? throw new ArgumentNullException(nameof(executions));
            _proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
            _patchRegistry = patchRegistry
                ?? throw new ArgumentNullException(nameof(patchRegistry));
            _plannerRegistryFingerprint = plannerRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(plannerRegistryFingerprint));
        }

        public ImmutablePayload CaptureCanonicalState()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(SchemaVersion);
            writer.Write(_executions.Fingerprint.Digest.ToArray());
            writer.Write(_proposals.Fingerprint.Digest.ToArray());
            writer.Write(_patchRegistry.Fingerprint.Digest.ToArray());
            writer.Write(_plannerRegistryFingerprint.Digest.ToArray());
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }
    }
}
