using System;
using KSerialization;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Networking.Components
{
    [SerializationConfig(MemberSerialization.OptIn)]
    public sealed class NetworkIdentity : KMonoBehaviour
    {
        [Serialize]
        private long _netId;

        [Serialize]
        private long _lifecycleRevision;

        public long NetId => _netId;
        public long LifecycleRevision => _lifecycleRevision;

        internal void ObserveBinding(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if ((_netId != 0 || _lifecycleRevision != 0)
                && (_netId != identity.NetId
                    || _lifecycleRevision != identity.Revision))
                throw new InvalidOperationException(
                    "Native identity view conflicts with the authoritative lifecycle binding.");
            _netId = identity.NetId;
            _lifecycleRevision = identity.Revision;
        }

        internal void ClearBinding(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (_netId != identity.NetId
                || _lifecycleRevision != identity.Revision)
                throw new InvalidOperationException(
                    "Native identity view cannot clear a different lifecycle binding.");
            _netId = 0;
            _lifecycleRevision = 0;
        }
    }
}
