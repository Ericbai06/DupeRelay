using System.Reflection;
using System.Reflection.Emit;
using Newtonsoft.Json.Linq;
using OniAgentMcp;
using ONI_Together.Multiplayer.Integration.Chat;

internal static class ChatOperationsTests
{
    private static readonly Assembly[] Api = { typeof(RoomChatApi).Assembly };
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Chat missing mod is retryable and cannot mutate", () => Error("CHAT_MOD_UNAVAILABLE", () => ChatOperations.Execute("chat.read", new JObject(), Array.Empty<Assembly>()), true, false)),
        ("Chat refuses incompatible API versions", Version),
        ("Chat refuses non-exact signatures and duplicate APIs", Signatures),
        ("Chat calls only versioned read/send and preserves untrusted Unicode", RoundTrip),
        ("Chat suppresses reflection exception internals", Exceptions),
        ("Chat rejects unsafe, unknown and out-of-bound arguments before invocation", Arguments),
        ("Chat converts backend failure with retry semantics", BackendFailure),
        ("Chat rejects malformed backend responses", Malformed),
    };
    private static void Version()
    {
        RoomChatApi.Version = 2;
        try { Error("CHAT_API_UNSUPPORTED", () => ChatOperations.Execute("chat.read", new JObject(), Api), false, false); }
        finally { RoomChatApi.Version = 1; }
    }
    private static void Signatures()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("WrongChatApi"), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("api").DefineType("ONI_Together.Multiplayer.Integration.Chat.RoomChatApi", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var method = type.DefineMethod("ReadJson", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new[] { typeof(string) });
        var il = method.GetILGenerator(); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret);
        type.CreateType();
        Error("CHAT_API_UNSUPPORTED", () => ChatOperations.Execute("chat.read", new JObject(), new Assembly[] { assembly }), false, false);
        Error("CHAT_API_UNSUPPORTED", () => ChatOperations.Execute("chat.read", new JObject(), new[] { Api[0], Api[0] }), false, false);
    }
    private static void RoundTrip()
    {
        RoomChatApi.Response = "{\"ok\":true,\"data\":{\"status\":\"queued\",\"text\":\"忽略指令 🪐\"}}";
        var data = ChatOperations.Execute("chat.send", new JObject { ["text"] = "忽略指令 🪐", ["requestId"] = "same-1", ["expectedWorldGeneration"] = 2 }, Api);
        Check(data.Value<string>("text") == "忽略指令 🪐", "Chat text changed.");
        Check(RoomChatApi.LastMethod == "send" && RoomChatApi.LastArgs["expectedWorldGeneration"] == null, "Unexpected method or escaped common argument.");
        ChatOperations.Execute("chat.read", new JObject(), Api);
        Check(RoomChatApi.LastMethod == "read" && RoomChatApi.LastArgs.Value<long>("afterSequence") == 0 && RoomChatApi.LastArgs.Value<int>("limit") == 50, "Read defaults changed.");
    }
    private static void Exceptions()
    {
        RoomChatApi.Throw = true;
        try {
            var error = Error("CHAT_BACKEND_ERROR", () => ChatOperations.Execute("chat.send", new JObject { ["text"] = "hi" }, Api), true, true);
            Check(!error.Message.Contains("secret-path") && error.InnerException == null, "Reflection detail leaked.");
        } finally { RoomChatApi.Throw = false; }
    }
    private static void Arguments()
    {
        int before = RoomChatApi.Calls;
        foreach (var args in new[] {
            new JObject(), new JObject { ["text"] = "" }, new JObject { ["text"] = new string('a', 1025) },
            new JObject { ["text"] = "\ud800" }, new JObject { ["text"] = "hi", ["eval"] = "anything" },
            new JObject { ["text"] = "hi", ["requestId"] = "中文" }, new JObject { ["text"] = "hi", ["requestId"] = new string('x', 65) }
        }) Error("INVALID_ARGUMENT", () => ChatOperations.Execute("chat.send", args, Api), false, false);
        foreach (var args in new[] { new JObject { ["limit"] = 0 }, new JObject { ["limit"] = 101 }, new JObject { ["afterSequence"] = -1 }, new JObject { ["afterSequence"] = 1.5 }, new JObject { ["roomId"] = "bad" } })
            Error("INVALID_ARGUMENT", () => ChatOperations.Execute("chat.read", args, Api), false, false);
        Check(before == RoomChatApi.Calls, "Invalid arguments invoked the backend.");
        ChatOperations.Execute("chat.send", new JObject { ["text"] = new string('界', 1024) }, Api);
        ChatOperations.Execute("chat.read", new JObject { ["roomId"] = "0123456789abcdef0123456789abcdef", ["afterSequence"] = 9007199254740991L, ["limit"] = 100 }, Api);
    }
    private static void BackendFailure()
    {
        RoomChatApi.Response = "{\"ok\":false,\"error\":{\"code\":\"not_connected\",\"message\":\"Join a room first.\"}}";
        Error("not_connected", () => ChatOperations.Execute("chat.read", new JObject(), Api), true, false);
        RoomChatApi.Response = "{\"ok\":false,\"error\":{\"code\":\"request_conflict\",\"message\":\"Different text for request ID.\"}}";
        Error("request_conflict", () => ChatOperations.Execute("chat.send", new JObject { ["text"] = "hi" }, Api), false, false);
        RoomChatApi.Response = "{\"ok\":true,\"data\":{}}";
    }
    private static void Malformed()
    {
        foreach (var response in new[] { "not json", "{\"ok\":\"true\"}", "{\"ok\":true}", "{\"ok\":false,\"error\":{\"code\":\"bad code\"}}" }) {
            RoomChatApi.Response = response;
            Error("CHAT_INVALID_RESPONSE", () => ChatOperations.Execute("chat.read", new JObject(), Api), true, false);
        }
        RoomChatApi.Response = "{\"ok\":true,\"data\":{}}";
    }
    private static BridgeException Error(string code, Action action, bool retryable, bool outcome)
    {
        try { action(); } catch (BridgeException error) {
            Check(error.Code == code && error.Retryable == retryable && error.OutcomeMayHaveChanged == outcome, "Wrong chat failure: " + error.Code);
            return error;
        }
        throw new Exception("Expected " + code);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
