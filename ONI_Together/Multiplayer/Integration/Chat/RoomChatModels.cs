using System;
using System.Collections.Generic;
using System.Text;

namespace ONI_Together.Multiplayer.Integration.Chat
{
    public sealed class RoomChatMessage
    {
        public long Sequence { get; internal set; }
        public string RequestId { get; internal set; }
        public string Text { get; internal set; }
        public string SenderId { get; internal set; }
        public string SenderName { get; internal set; }
        public bool Host { get; internal set; }
        public string TimestampUtc { get; internal set; }
    }
    public sealed class RoomChatRequestStatus
    {
        public string RequestId { get; internal set; }
        public string Status { get; internal set; }
        public long? Sequence { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string ErrorMessage { get; internal set; }
    }
    public sealed class RoomChatReadResult
    {
        public bool Ok { get; internal set; } = true;
        public string ErrorCode { get; internal set; }
        public string ErrorMessage { get; internal set; }
        public bool Available { get; internal set; }
        public string RoomId { get; internal set; }
        public string SelfSenderId { get; internal set; }
        public long NextSequence { get; internal set; }
        public long OldestSequence { get; internal set; }
        public bool HasMore { get; internal set; }
        public bool ResetRequired { get; internal set; }
        public IReadOnlyList<RoomChatMessage> Messages { get; internal set; } = Array.Empty<RoomChatMessage>();
        public IReadOnlyList<RoomChatRequestStatus> Requests { get; internal set; } = Array.Empty<RoomChatRequestStatus>();
    }
    public sealed class RoomChatSendResult
    {
        public bool Ok { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string ErrorMessage { get; internal set; }
        public string RoomId { get; internal set; }
        public string RequestId { get; internal set; }
        public string Status { get; internal set; }
        public long? Sequence { get; internal set; }
        internal static RoomChatSendResult Error(string code, string message)
            => new RoomChatSendResult { ErrorCode = code, ErrorMessage = message };
    }
    internal static class RoomChatValidation
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal static bool Text(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1024) return false;
            foreach (char c in value) if (char.IsControl(c) && c != '\n' && c != '\t') return false;
            try { return Utf8.GetByteCount(value) <= 4096; }
            catch (EncoderFallbackException) { return false; }
        }
        internal static bool RequestId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
            foreach (char c in value) if (!(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') && c != '.' && c != '_' && c != ':' && c != '-') return false;
            return true;
        }
        internal static bool RoomId(string value) => Guid.TryParseExact(value, "N", out _);
    }
    public static class RoomChatService
    {
        private static Transport.NetworkRoomChatChannel _channel;
        internal static void Bind(Transport.NetworkRoomChatChannel channel) => _channel = channel;
        public static RoomChatReadResult Read(long afterSequence = 0, int limit = 50, string roomId = null)
        {
            if (afterSequence < 0 || limit < 1 || limit > 100 || (roomId != null && !RoomChatValidation.RoomId(roomId)))
                return new RoomChatReadResult { Ok = false, ErrorCode = "invalid_arguments", ErrorMessage = "Invalid chat cursor, limit or roomId." };
            return _channel?.Read(afterSequence, limit, roomId) ?? new RoomChatReadResult();
        }
        public static RoomChatSendResult Send(string text, string requestId = null)
        {
            if (!RoomChatValidation.Text(text) || (requestId != null && !RoomChatValidation.RequestId(requestId)))
                return RoomChatSendResult.Error("invalid_arguments", "Chat requires 1 to 1024 characters, valid UTF-8 and a bounded ASCII requestId.");
            return _channel?.Send(text, requestId ?? Guid.NewGuid().ToString("N"))
                ?? RoomChatSendResult.Error("unavailable", "No multiplayer room is available.");
        }
    }
}
