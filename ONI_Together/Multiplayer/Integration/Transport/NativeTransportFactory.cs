using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;
using ONI_Together.Multiplayer.Integration.Transport.Native.Steam;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class NativeTransportFactory
        : INativeTransportFactory
    {
        public bool TryCreateHost(
            NativeIngress ingress,
            INativeHostTransportConfiguration configuration,
            out INativeTransportLifecycle lifecycle)
        {
            lifecycle = null;
            if (ingress == null || configuration == null)
                return false;
            if (configuration is CompositeHostTransportConfiguration)
            {
                lifecycle = new CompositeNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is SteamCompositeHostTransportConfiguration)
            {
                lifecycle = new CompositeSteamNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is RiptideHostTransportConfiguration)
            {
                lifecycle = new RiptideNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is LoopbackHostTransportConfiguration)
            {
                lifecycle = new LoopbackNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is SteamworksHostTransportConfiguration)
            {
                lifecycle = new SteamworksNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            return false;
        }

        public bool TryCreateClient(
            NativeIngress ingress,
            INativeClientTransportConfiguration configuration,
            out INativeTransportLifecycle lifecycle)
        {
            lifecycle = null;
            if (ingress == null || configuration == null)
                return false;
            if (configuration is RiptideClientTransportConfiguration)
            {
                lifecycle = new RiptideNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is LoopbackClientTransportConfiguration)
            {
                lifecycle = new LoopbackNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            if (configuration is SteamworksClientTransportConfiguration)
            {
                lifecycle = new SteamworksNativeTransportLifecycle(
                    ingress, new NativeConnectionGenerationAllocator());
                return true;
            }
            return false;
        }
    }
}
