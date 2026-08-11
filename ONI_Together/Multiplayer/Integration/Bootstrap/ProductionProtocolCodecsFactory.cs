using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public static class ProductionProtocolCodecsFactory
    {
        public static ProductionProtocolCodecs Create()
            => new ProductionProtocolCodecs(
                CanonicalWireProtocol.CreateCommandCodec(),
                CanonicalWireProtocol.CreateTickStartCodec(),
                CanonicalWireProtocol.CreateTickCompletionCodec(),
                CanonicalWireProtocol.CreateAuthorityEnvelopeCodec(),
                CanonicalWireProtocol.CreateClientIntentEnvelopeCodec(),
                CanonicalWireProtocol.CreateReadyPreparedCodec(),
                CanonicalWireProtocol.CreateReadyPreparedAckCodec(),
                CanonicalWireProtocol.CreateReadyCommittedCodec());
    }
}
