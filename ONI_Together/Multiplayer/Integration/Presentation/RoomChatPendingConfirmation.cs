using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Integration.Chat;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>A queued request can only be confirmed by the authenticated local sender in its room.</summary>
    internal sealed class RoomChatPendingConfirmation
    {
        private string _requestId, _roomId, _originalText;
        internal bool HasRequest => _requestId != null;
        internal void Queue(string requestId, string roomId, string originalText = null)
        {
            _requestId = requestId;
            _roomId = roomId;
            _originalText = originalText;
        }
        internal void Clear() { _requestId = _roomId = _originalText = null; }
        internal bool Synchronize(RoomChatReadResult result)
        {
            if (!HasRequest || (result.Ok && result.Available
                && string.Equals(_roomId, result.RoomId, StringComparison.Ordinal))) return false;
            Clear();
            return true;
        }
        internal bool TryReject(IReadOnlyList<RoomChatRequestStatus> requests, out string originalText, out string errorCode)
        {
            originalText = errorCode = null;
            if (!HasRequest || requests == null) return false;
            foreach (RoomChatRequestStatus request in requests)
            {
                if (request.RequestId != _requestId || request.Status != "rejected") continue;
                originalText = _originalText;
                errorCode = request.ErrorCode;
                Clear();
                return true;
            }
            return false;
        }
        internal static string DescribeFailure(string errorCode, bool rejected)
            => errorCode == "rate_limited" ? "Please wait before sending again."
                : errorCode == "invalid_arguments" ? "Enter a message of 1 to 1024 characters."
                : errorCode == "unavailable" || errorCode == "not_connected" ? "Chat is disconnected."
                : rejected ? "The host rejected this message. Try again." : "Message could not be sent. Try again.";

        internal static string RecoverDraft(string currentDraft, string rejectedText)
            => string.IsNullOrEmpty(currentDraft) ? rejectedText ?? string.Empty : currentDraft;

        internal bool TryConfirm(RoomChatHistory history, string selfSenderId)
        {
            if (!HasRequest || !history.ContainsRequest(_requestId, selfSenderId)) return false;
            Clear();
            return true;
        }
    }
}
