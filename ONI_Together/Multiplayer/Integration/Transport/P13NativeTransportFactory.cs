namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class P13NativeTransportFactory
        : IP13NativeTransportFactory
    {
        public bool TryCreateHost(
            P13NativeIngress ingress,
            IP13NativeHostTransportConfiguration configuration,
            out IP13NativeTransportLifecycle lifecycle)
        {
            lifecycle = null;
            return false;
        }

        public bool TryCreateClient(
            P13NativeIngress ingress,
            IP13NativeClientTransportConfiguration configuration,
            out IP13NativeTransportLifecycle lifecycle)
        {
            lifecycle = null;
            return false;
        }
    }
}
