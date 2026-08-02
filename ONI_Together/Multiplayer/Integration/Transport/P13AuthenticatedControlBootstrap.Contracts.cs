using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class P13ControlBootstrapIncarnation
        : IEquatable<P13ControlBootstrapIncarnation>
    {
        public Guid Value { get; }

        internal P13ControlBootstrapIncarnation(Guid value)
        {
            Value = value != Guid.Empty
                ? value
                : throw new ArgumentException(
                    "A non-empty P13 bootstrap incarnation is required.",
                    nameof(value));
        }

        public bool Equals(P13ControlBootstrapIncarnation other)
            => other != null && Value.Equals(other.Value);

        public override bool Equals(object obj)
            => Equals(obj as P13ControlBootstrapIncarnation);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString("N");
    }

    public sealed class P13AuthenticatedControlBootstrapInputs
    {
        public IP13CanonicalWireIngress WireIngress { get; }
        public ClientSessionCapacities ClientCapacities { get; }

        public P13AuthenticatedControlBootstrapInputs(
            IP13CanonicalWireIngress wireIngress,
            ClientSessionCapacities clientCapacities)
        {
            WireIngress = wireIngress
                ?? throw new ArgumentNullException(nameof(wireIngress));
            ClientCapacities = clientCapacities
                ?? throw new ArgumentNullException(nameof(clientCapacities));
        }
    }

    internal enum P13AuthenticatedControlBootstrapState
    {
        Prepared = 1,
        GenerationPrepared = 2,
        GenerationActive = 3,
        Terminal = 4
    }
}
