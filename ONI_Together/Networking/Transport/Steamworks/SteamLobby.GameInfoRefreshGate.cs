using System;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
    internal sealed class LobbyGameInfoRefreshGate
    {
        private const double MinimumIntervalSeconds = 2d;
        private ulong _lobbyId;
        private string _signature;
        private double _nextPublish;

        internal bool ShouldPublish(ulong lobbyId, string signature, double nowSeconds)
        {
            bool sameLobby = lobbyId == _lobbyId;
            if (sameLobby && (string.Equals(signature, _signature, StringComparison.Ordinal)
                || nowSeconds < _nextPublish))
                return false;
            _lobbyId = lobbyId;
            _signature = signature;
            _nextPublish = nowSeconds + MinimumIntervalSeconds;
            return true;
        }
    }
}
