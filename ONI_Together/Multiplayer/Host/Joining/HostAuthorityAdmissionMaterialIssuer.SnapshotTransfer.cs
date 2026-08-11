using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed partial class HostAuthorityAdmissionMaterialIssuer
    {
        public bool IsExactTransfer(
            CanonicalSnapshot snapshot,
            SnapshotTransferIdentity transfer)
        {
            if (snapshot == null || transfer == null)
                return false;
            CanonicalEpochGeneration generation = snapshot.Manifest.PrefixAnchor
                .CanonicalGeneration;
            lock (_gate)
            {
                if (!ReferenceEquals(_freshGenesisTransfer, transfer)
                    || !_snapshotTransfers.IsExactTransfer(snapshot, transfer))
                    return false;
                return !TryReadFacts(
                        generation,
                        out HostGenerationAdmissionFacts facts)
                    || ReferenceEquals(facts.SnapshotTransfer, transfer);
            }
        }

        /// <summary>
        /// Mints the transfer identity for the artifact currently being served.
        /// </summary>
        /// <remarks>
        /// Issued once per published artifact rather than once per process. The
        /// host re-cuts its snapshot when a joiner arrives onto a world that has
        /// moved on, and each cut needs its own identity; the field keeps
        /// holding the newest, which is the only one IsExactTransfer should
        /// accept.
        /// </remarks>
        public SnapshotTransferIdentity CreateExactTransfer(
            SealedCanonicalArtifact artifact)
        {
            if (artifact == null)
                throw new System.ArgumentNullException(nameof(artifact));
            lock (_gate)
            {
                _freshGenesisTransfer = _snapshotTransfers.CreateExactTransfer(artifact);
                return _freshGenesisTransfer;
            }
        }
    }
}
