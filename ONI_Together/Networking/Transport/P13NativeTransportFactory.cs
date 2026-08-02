using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport.Steam;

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
            if (ingress == null || configuration == null)
                return false;
            if (configuration is P13RiptideHostTransportConfiguration)
            {
                lifecycle = new P13RiptideNativeTransportLifecycle(ingress);
                return true;
            }
            if (configuration is P13SteamworksHostTransportConfiguration)
            {
                lifecycle = new P13SteamworksNativeTransportLifecycle(ingress);
                return true;
            }
            return false;
        }

        public bool TryCreateClient(
            P13NativeIngress ingress,
            IP13NativeClientTransportConfiguration configuration,
            out IP13NativeTransportLifecycle lifecycle)
        {
            lifecycle = null;
            if (ingress == null || configuration == null)
                return false;
            if (configuration is P13RiptideClientTransportConfiguration)
            {
                lifecycle = new P13RiptideNativeTransportLifecycle(ingress);
                return true;
            }
            if (configuration is P13SteamworksClientTransportConfiguration)
            {
                lifecycle = new P13SteamworksNativeTransportLifecycle(ingress);
                return true;
            }
            return false;
        }
    }
}
