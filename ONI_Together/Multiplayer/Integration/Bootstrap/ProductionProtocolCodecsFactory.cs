using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public static class ProductionProtocolCodecsFactory
    {
        public static ProductionProtocolCodecs Create()
            => new ProductionProtocolCodecs(
                P13CanonicalWireProtocol.CreateCommandCodec(),
                P13CanonicalWireProtocol.CreateTickStartCodec(),
                P13CanonicalWireProtocol.CreateTickCompletionCodec(),
                P13CanonicalWireProtocol.CreateAuthorityEnvelopeCodec(),
                P13CanonicalWireProtocol.CreateClientIntentEnvelopeCodec(),
                P13CanonicalWireProtocol.CreateReadyPreparedCodec(),
                P13CanonicalWireProtocol.CreateReadyCommittedCodec());
    }
}
