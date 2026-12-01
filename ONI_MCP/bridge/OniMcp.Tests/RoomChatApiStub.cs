using Newtonsoft.Json.Linq;

namespace ONI_Together.Multiplayer.Integration.Chat;
// Exact optional API only; no Unity or mod dependency is loaded into these tests.
public static class RoomChatApi
{
    public static int Version = 1;
    public static int ApiVersion => Version;
    public static bool Throw;
    public static int Calls;
    public static string Response = "{\"ok\":true,\"data\":{}}";
    public static string LastMethod;
    public static JObject LastArgs;
    public static string ReadJson(string args) => Invoke("read", args);
    public static string SendJson(string args) => Invoke("send", args);
    private static string Invoke(string method, string args)
    {
        Calls++;
        if (Throw) throw new Exception("secret-path and reflection stack");
        LastMethod = method; LastArgs = JObject.Parse(args);
        return Response;
    }
}
