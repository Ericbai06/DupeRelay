using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostWorldActivationProof
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public string SnapshotId { get; }
        public CommandPrefixAnchor CutPrefix { get; }
        public AppliedSimulationReceipt HostAppliedReceipt { get; }

        internal HostWorldActivationProof(
            CanonicalEpochGeneration canonicalGeneration,
            string snapshotId,
            CommandPrefixAnchor cutPrefix,
            AppliedSimulationReceipt hostAppliedReceipt)
        {
            CanonicalGeneration = canonicalGeneration;
            SnapshotId = snapshotId;
            CutPrefix = cutPrefix;
            HostAppliedReceipt = hostAppliedReceipt;
        }
    }

    public sealed class HostWorldActivationRecord
    {
        public HostWorldActivationProof Proof { get; }
        internal HostWorldActivationRecord(HostWorldActivationProof proof)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
        }
    }

    public interface IHostWorldActivationReservation : IDisposable
    {
        void PublishActivatedWithoutCallbacksOrFailure();
    }

    public interface IHostWorldLifecycleActivationPort
    {
        bool TryReserveNonReentrant(
            HostWorldActivationProof proof,
            out IHostWorldActivationReservation reservation);
    }
}
