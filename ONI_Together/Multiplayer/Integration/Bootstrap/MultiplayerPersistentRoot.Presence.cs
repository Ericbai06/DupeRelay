using ONI_Together.Multiplayer.Integration.Presentation;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed partial class MultiplayerPersistentRoot
    {
        private NetworkPlayerPresenceChannel _playerPresence;
        internal void BindPlayerPresence(ProductionProcessTransportBindingSlot transport)
        {
            _playerPresence = new NetworkPlayerPresenceChannel(
                () => transport.PresenceDirectory, transport,
                () => WorldLoadDispatchGate.Phase == WorldLoadDispatchPhase.Live
                    ? WorldLoadDispatchGate.CaptureStatus().CanonicalGeneration ?? 0 : 0,
                () => _roles.TryGet(out MultiplayerRuntimeRole role)
                    && role == MultiplayerRuntimeRole.Host);
            PlayerPresenceService.Bind(_playerPresence);
        }
    }
}
