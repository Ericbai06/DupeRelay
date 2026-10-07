using System;
using System.Collections.Generic;
using System.Text;
using ONI_Together.Multiplayer.Integration.Chat;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Bounded display cache. Message payloads are always rendered as literal text.</summary>
    internal sealed class RoomChatHistory
    {
        internal const int Limit = 256;
        private readonly List<RoomChatMessage> _messages = new List<RoomChatMessage>();
        internal string RoomId { get; private set; }
        internal long AfterSequence { get; private set; }
        internal int Count => _messages.Count;

        internal bool Apply(RoomChatReadResult result)
        {
            bool changed = false;
            if (result.ResetRequired || !string.Equals(RoomId, result.RoomId, StringComparison.Ordinal))
            {
                _messages.Clear();
                AfterSequence = 0;
                RoomId = result.RoomId;
                changed = true;
            }
            foreach (RoomChatMessage message in result.Messages)
            {
                if (message.Sequence <= AfterSequence) continue;
                _messages.Add(message);
                AfterSequence = message.Sequence;
                changed = true;
            }
            if (_messages.Count > Limit) _messages.RemoveRange(0, _messages.Count - Limit);
            return changed;
        }

        internal bool ContainsRequest(string requestId, string senderId)
            => requestId != null && !string.IsNullOrEmpty(senderId)
                && _messages.Exists(message => message.RequestId == requestId && message.SenderId == senderId);

        internal string Render(bool chinese)
        {
            if (_messages.Count == 0) return chinese ? "还没有消息。" : "No messages yet.";
            var text = new StringBuilder();
            foreach (RoomChatMessage message in _messages)
            {
                if (text.Length > 0) text.Append("\n\n");
                text.Append(message.Host ? (chinese ? "房主" : "HOST") : (chinese ? "玩家" : "PLAYER"));
                text.Append(" · ").Append(SingleLine(message.SenderName));
                if (DateTimeOffset.TryParse(message.TimestampUtc, out DateTimeOffset time))
                    text.Append(" · ").Append(time.ToLocalTime().ToString("HH:mm"));
                text.Append('\n').Append(message.Text);
            }
            return text.ToString();
        }

        private static string SingleLine(string name)
            => (name ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
    }
}
