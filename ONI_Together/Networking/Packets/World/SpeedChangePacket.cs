using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.World
{
    public sealed class SpeedChangePacket : IPacket
    {
        public enum SpeedState : int
        {
            Paused = -1,
            Normal = 0,
            Double = 1,
            Triple = 2
        }

        internal enum BarrierTransition : byte
        {
            None = 0,
            Pause = 1,
            Restore = 2,
            CanonicalCut = 3
        }

        public SpeedState Speed { get; private set; }
        internal BarrierTransition Transition { get; private set; }

        public SpeedChangePacket() { }

        public SpeedChangePacket(SpeedState speed)
        {
            if (!IsValidSpeed(speed))
                throw new InvalidDataException("Invalid gameplay speed proposal.");
            Speed = speed;
        }

        public void Serialize(BinaryWriter writer)
        {
            if (!IsValidSpeed(Speed) || Transition != BarrierTransition.None)
                throw new InvalidDataException(
                    "Legacy speed ingress carries gameplay proposals only.");
            writer.Write((int)Speed);
            writer.Write((byte)Transition);
        }

        public void Deserialize(BinaryReader reader)
        {
            SpeedState speed = (SpeedState)reader.ReadInt32();
            BarrierTransition transition = (BarrierTransition)reader.ReadByte();
            if (!IsValidSpeed(speed) || transition != BarrierTransition.None)
                throw new InvalidDataException(
                    "Legacy speed ingress carries gameplay proposals only.");
            Speed = speed;
            Transition = transition;
        }

        public void OnDispatched()
            => throw new InvalidDataException(
                "Gameplay speed uses typed World proposal ingress.");

        private static bool IsValidSpeed(SpeedState speed)
            => speed is SpeedState.Paused or SpeedState.Normal
                or SpeedState.Double or SpeedState.Triple;
    }
}
