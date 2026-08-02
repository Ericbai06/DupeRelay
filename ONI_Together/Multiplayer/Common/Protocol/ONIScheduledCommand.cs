using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class ONIScheduledCommand
    {
        public int ProtocolVersion { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long Sequence { get; }
        public CommandKind Kind { get; }
        public CommandScope Scope { get; }
        public SyncTargetId Target { get; }
        public LogicalPeerId SourcePeer { get; }
        public string CausalKey { get; }
        public ImmutablePayload Payload { get; }
        public RegistryId RegistryId { get; }

        public ONIScheduledCommand(
            int protocolVersion,
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long sequence,
            CommandKind kind,
            CommandScope scope,
            SyncTargetId target,
            LogicalPeerId sourcePeer,
            string causalKey,
            ImmutablePayload payload,
            RegistryId registryId)
        {
            Validate(protocolVersion, canonicalGeneration, tick, sequence, kind, scope, target, causalKey);
            ProtocolVersion = protocolVersion;
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            Sequence = sequence;
            Kind = kind;
            Scope = scope;
            Target = target;
            SourcePeer = sourcePeer ?? throw new ArgumentNullException(nameof(sourcePeer));
            CausalKey = causalKey;
            Payload = payload == null
                ? throw new ArgumentNullException(nameof(payload))
                : new ImmutablePayload(payload.ToArray());
            RegistryId = registryId ?? throw new ArgumentNullException(nameof(registryId));
        }

        private static void Validate(
            int protocolVersion,
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long sequence,
            CommandKind kind,
            CommandScope scope,
            SyncTargetId target,
            string causalKey)
        {
            if (protocolVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (sequence <= 0)
                throw new ArgumentOutOfRangeException(nameof(sequence));
            if (!kind.IsValid)
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (scope != target.Scope)
                throw new ArgumentException("Command scope must equal target scope.", nameof(scope));
            if (string.IsNullOrWhiteSpace(causalKey))
                throw new ArgumentException("Causal key is required.", nameof(causalKey));
            if (causalKey.Length > 256)
                throw new ArgumentOutOfRangeException(nameof(causalKey));
        }
    }
}
