using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ONI_Together.Multiplayer.Integration.Chat
{
    public static class RoomChatApi
    {
        public static int ApiVersion => 1;
        public static string ReadJson(string argsJson)
        {
            try
            {
                JObject args = Arguments(argsJson);
                long after = ReadInteger(args, "afterSequence", 0);
                long limit = ReadInteger(args, "limit", 50);
                string room = ReadString(args, "roomId", false);
                if (limit < 1 || limit > 100) return Error("invalid_arguments", "limit must be 1 through 100.");
                RoomChatReadResult result = RoomChatService.Read(after, (int)limit, room);
                if (!result.Ok) return Error(result.ErrorCode, result.ErrorMessage);
                var messages = new JArray();
                foreach (RoomChatMessage m in result.Messages) messages.Add(new JObject {
                    ["sequence"] = m.Sequence, ["requestId"] = m.RequestId, ["text"] = m.Text,
                    ["senderId"] = m.SenderId, ["senderName"] = m.SenderName, ["host"] = m.Host,
                    ["timestampUtc"] = m.TimestampUtc });
                var requests = new JArray();
                foreach (RoomChatRequestStatus request in result.Requests)
                {
                    var data = new JObject { ["requestId"] = request.RequestId, ["status"] = request.Status };
                    if (request.Sequence.HasValue) data["sequence"] = request.Sequence.Value;
                    if (request.ErrorCode != null) { data["errorCode"] = request.ErrorCode; data["errorMessage"] = request.ErrorMessage; }
                    requests.Add(data);
                }
                return Success(new JObject { ["available"] = result.Available, ["roomId"] = result.RoomId,
                    ["selfSenderId"] = result.SelfSenderId, ["nextSequence"] = result.NextSequence, ["oldestSequence"] = result.OldestSequence,
                    ["hasMore"] = result.HasMore, ["resetRequired"] = result.ResetRequired, ["messages"] = messages, ["requests"] = requests });
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException)
            { return Error("invalid_arguments", "Invalid chat read arguments."); }
        }
        public static string SendJson(string argsJson)
        {
            try
            {
                JObject args = Arguments(argsJson);
                RoomChatSendResult result = RoomChatService.Send(ReadString(args, "text", true), ReadString(args, "requestId", false));
                if (!result.Ok) return Error(result.ErrorCode, result.ErrorMessage);
                var data = new JObject { ["roomId"] = result.RoomId, ["requestId"] = result.RequestId, ["status"] = result.Status };
                if (result.Sequence.HasValue) data["sequence"] = result.Sequence.Value;
                return Success(data);
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException)
            { return Error("invalid_arguments", "Invalid chat send arguments."); }
        }
        private static JObject Arguments(string json)
        {
            if (json != null && json.Length > 16384) throw new ArgumentException();
            if (string.IsNullOrWhiteSpace(json)) return new JObject();
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 8 };
            var args = JObject.Load(reader);
            if (reader.Read()) throw new ArgumentException();
            return args;
        }
        private static long ReadInteger(JObject args, string key, long fallback)
        { var token = args[key]; if (token == null) return fallback; if (token.Type != JTokenType.Integer) throw new ArgumentException(); return token.Value<long>(); }
        private static string ReadString(JObject args, string key, bool required)
        { var token = args[key]; if (token == null && !required) return null; if (token == null || token.Type != JTokenType.String) throw new ArgumentException(); return token.Value<string>(); }
        private static string Success(JObject data) => new JObject { ["ok"] = true, ["data"] = data }.ToString(Formatting.None);
        private static string Error(string code, string message) => new JObject { ["ok"] = false,
            ["error"] = new JObject { ["code"] = code, ["message"] = message } }.ToString(Formatting.None);
    }
}
