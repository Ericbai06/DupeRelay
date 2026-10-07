using ONI_Together.Multiplayer.Integration.Chat;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed partial class MultiplayerPersistentRoot
    {
        private NetworkRoomChatChannel _roomChat;
        internal void BindRoomChat(ProductionProcessTransportBindingSlot transport)
        {
            _roomChat = new NetworkRoomChatChannel(() => transport.PresenceDirectory, transport,
                () => (WorldLoadDispatchGate.Phase == WorldLoadDispatchPhase.Live
                        || SessionRecovery.IsHoldingWorld) && _roles.TryGet(out _),
                () => _roles.TryGet(out MultiplayerRuntimeRole role) && role == MultiplayerRuntimeRole.Host);
            RoomChatService.Bind(_roomChat);
        }
    }
}
