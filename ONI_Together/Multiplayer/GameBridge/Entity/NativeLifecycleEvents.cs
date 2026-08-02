using System;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum NativeLifecycleObservationKind
    {
        Spawned = 1,
        CleanedUp = 2
    }

    public sealed class NativeLifecycleObservation
    {
        public NativeLifecycleObservationKind Kind { get; }
        public long NetId { get; }
        public long Revision { get; }
        public int WorldId { get; }
        public int PrefabHash { get; }

        public NativeLifecycleObservation(
            NativeLifecycleObservationKind kind,
            long netId,
            long revision,
            int worldId,
            int prefabHash)
        {
            if (!Enum.IsDefined(typeof(NativeLifecycleObservationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (netId <= 0 || revision <= 0)
                throw new ArgumentOutOfRangeException(nameof(netId));
            if (worldId < 0 || prefabHash == 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            Kind = kind;
            NetId = netId;
            Revision = revision;
            WorldId = worldId;
            PrefabHash = prefabHash;
        }
    }

    public interface INativeLifecycleObservationSink
    {
        void Record(NativeLifecycleObservation observation);
    }
}
