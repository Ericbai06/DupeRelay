using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed partial class P13HostAuthorityAdmissionMaterialIssuer
    {
        public bool IsExactTransfer(
            CanonicalSnapshot snapshot,
            P13SnapshotTransferIdentity transfer)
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
                        out P13HostGenerationAdmissionFacts facts)
                    || ReferenceEquals(facts.SnapshotTransfer, transfer);
            }
        }

        public P13SnapshotTransferIdentity CreateExactTransfer(
            P13SealedCanonicalArtifact artifact)
        {
            if (artifact == null)
                throw new System.ArgumentNullException(nameof(artifact));
            lock (_gate)
            {
                if (_freshGenesisTransfer != null)
                    throw new System.InvalidOperationException(
                        "Fresh-genesis snapshot transfer identity is already issued.");
                _freshGenesisTransfer = _snapshotTransfers.CreateExactTransfer(artifact);
                return _freshGenesisTransfer;
            }
        }
    }
}
