using Newtonsoft.Json.Linq;

namespace OniAgentMcp;

// Only the Unity-owned metadata/envelope is replaced. The HTTP listener and ledger are production code.
public static class BridgeRuntime
{
    public static string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public static int WorldGeneration { get; set; }

    public static JObject Error(string id, string code, string message, bool outcomeMayHaveChanged) => new JObject {
        ["id"] = id, ["ok"] = false, ["sessionId"] = SessionId, ["worldGeneration"] = WorldGeneration,
        ["error"] = new JObject { ["code"] = code, ["message"] = message, ["outcomeMayHaveChanged"] = outcomeMayHaveChanged }
    };
}
