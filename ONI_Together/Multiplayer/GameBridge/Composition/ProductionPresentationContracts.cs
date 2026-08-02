using System;

namespace ONI_Together.Multiplayer.GameBridge.Composition
{
    public interface IProductionPresentationMessage { }

    public interface IProductionPresentationPort
    {
        bool TryPresent(IProductionPresentationMessage message);
    }

    public sealed class ProductionChatPresentation : IProductionPresentationMessage
    {
        public ulong SenderId { get; }
        public ulong Sequence { get; }
        public string SenderName { get; }
        public string Message { get; }
        public float Red { get; }
        public float Green { get; }
        public float Blue { get; }
        public float Alpha { get; }
        public long Timestamp { get; }

        public ProductionChatPresentation(
            ulong senderId,
            ulong sequence,
            string senderName,
            string message,
            float red,
            float green,
            float blue,
            float alpha,
            long timestamp)
        {
            if (senderId == 0 || sequence == 0 || timestamp < 0)
                throw new ArgumentOutOfRangeException(nameof(senderId));
            if (string.IsNullOrWhiteSpace(senderName)
                || string.IsNullOrWhiteSpace(message))
            {
                throw new ArgumentException("Chat sender and message are required.");
            }
            if (!IsColor(red) || !IsColor(green)
                || !IsColor(blue) || !IsColor(alpha))
            {
                throw new ArgumentOutOfRangeException(nameof(red));
            }
            SenderId = senderId;
            Sequence = sequence;
            SenderName = senderName;
            Message = message;
            Red = red;
            Green = green;
            Blue = blue;
            Alpha = alpha;
            Timestamp = timestamp;
        }

        private static bool IsColor(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value)
               && value >= 0f && value <= 1f;
    }
}
