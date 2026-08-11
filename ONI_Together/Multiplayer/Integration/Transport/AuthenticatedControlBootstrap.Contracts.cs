using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class ControlBootstrapIncarnation
        : IEquatable<ControlBootstrapIncarnation>
    {
        public Guid Value { get; }

        internal ControlBootstrapIncarnation(Guid value)
        {
            Value = value != Guid.Empty
                ? value
                : throw new ArgumentException(
                    "A non-empty  bootstrap incarnation is required.",
                    nameof(value));
        }

        public bool Equals(ControlBootstrapIncarnation other)
            => other != null && Value.Equals(other.Value);

        public override bool Equals(object obj)
            => Equals(obj as ControlBootstrapIncarnation);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString("N");
    }

    public sealed class AuthenticatedControlBootstrapInputs
    {
        public ICanonicalWireIngress WireIngress { get; }
        public ClientSessionCapacities ClientCapacities { get; }
        public IHostGenerationAdmissionFactsSource HostGenerationFacts { get; }
        public ISnapshotTransferVerifier SnapshotTransfers { get; }
        /// <summary>
        /// Mints the transfer identity for each re-cut of the served world.
        /// </summary>
        public ISnapshotTransferIdentitySource SnapshotTransferIdentities { get; }
        public SealedArtifactTransferHandoff ClientSnapshotTarget { get; }

        public AuthenticatedControlBootstrapInputs(
            ICanonicalWireIngress wireIngress,
            ClientSessionCapacities clientCapacities,
            IHostGenerationAdmissionFactsSource hostGenerationFacts,
            ISnapshotTransferVerifier snapshotTransfers,
            ISnapshotTransferIdentitySource snapshotTransferIdentities,
            SealedArtifactTransferHandoff clientSnapshotTarget)
        {
            SnapshotTransferIdentities = snapshotTransferIdentities
                ?? throw new ArgumentNullException(nameof(snapshotTransferIdentities));
            WireIngress = wireIngress
                ?? throw new ArgumentNullException(nameof(wireIngress));
            ClientCapacities = clientCapacities
                ?? throw new ArgumentNullException(nameof(clientCapacities));
            HostGenerationFacts = hostGenerationFacts
                ?? throw new ArgumentNullException(nameof(hostGenerationFacts));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            ClientSnapshotTarget = clientSnapshotTarget
                ?? throw new ArgumentNullException(nameof(clientSnapshotTarget));
        }
    }

    internal enum AuthenticatedControlBootstrapState
    {
        Prepared = 1,
        GenerationPrepared = 2,
        GenerationActive = 3,
        Terminal = 4
    }
}
