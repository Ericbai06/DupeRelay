using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public static class CanonicalWireProtocol
    {
        public const int RegularSchemaVersion = 1;
        public const int MaximumRegularEnvelopeBytes =
            SyncProtocolLimits.MaximumPayloadBytes;

        public const int MaximumRegistryIdCharacters = 128;
        public const int MaximumProposalRegistryIdCharacters =
            MaximumRegistryIdCharacters;
        public const int MaximumClientIntentCausalKeyCharacters = 256;
        public const int MaximumUtf8BytesPerCharacter = 3;
        public const int MaximumProposalRegistryIdUtf8Bytes =
            MaximumProposalRegistryIdCharacters * MaximumUtf8BytesPerCharacter;
        public const int MaximumClientIntentCausalKeyUtf8Bytes =
            MaximumClientIntentCausalKeyCharacters * MaximumUtf8BytesPerCharacter;

        public const int AuthorityFrameHeaderBytes =
            sizeof(uint)
            + sizeof(int)
            + sizeof(int)
            + sizeof(long)
            + sizeof(long)
            + sizeof(int)
            + sizeof(long)
            + sizeof(long)
            + sizeof(long)
            + ImmutableDigest.Sha256Length
            + sizeof(long)
            + sizeof(int);
        public const int MaximumCommandBytes =
            MaximumRegularEnvelopeBytes - AuthorityFrameHeaderBytes;

        public const int ClientIntentEnvelopeHeaderBytes =
            sizeof(uint) + sizeof(int) + sizeof(int);
        public const int ClientIntentLengthPrefixCount = 3;
        public const int MaximumClientIntentMetadataBytes =
            ClientIntentEnvelopeHeaderBytes
            + ClientIntentLengthPrefixCount * sizeof(int)
            + MaximumProposalRegistryIdUtf8Bytes
            + MaximumClientIntentCausalKeyUtf8Bytes;
        public const int MaximumClientProposalBytes =
            MaximumRegularEnvelopeBytes - MaximumClientIntentMetadataBytes;

        public static CommandCodec CreateCommandCodec()
            => new CommandCodec(RegularSchemaVersion, MaximumCommandBytes);

        public static TickStartFrameCodec CreateTickStartCodec()
            => new TickStartFrameCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);

        public static TickCompletionFrameCodec CreateTickCompletionCodec()
            => new TickCompletionFrameCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);

        public static AuthorityFrameEnvelopeCodec CreateAuthorityEnvelopeCodec()
            => new AuthorityFrameEnvelopeCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);

        public static ClientIntentEnvelopeCodec CreateClientIntentEnvelopeCodec()
            => new ClientIntentEnvelopeCodec(
                RegularSchemaVersion,
                MaximumClientProposalBytes,
                MaximumRegularEnvelopeBytes);

        public static ReadyPreparedMessageCodec CreateReadyPreparedCodec()
            => new ReadyPreparedMessageCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);

        public static ReadyPreparedAckCodec CreateReadyPreparedAckCodec()
            => new ReadyPreparedAckCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);

        public static ReadyCommittedMessageCodec CreateReadyCommittedCodec()
            => new ReadyCommittedMessageCodec(
                RegularSchemaVersion,
                MaximumRegularEnvelopeBytes);
    }
}
