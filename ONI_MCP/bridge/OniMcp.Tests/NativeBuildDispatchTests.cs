using Newtonsoft.Json.Linq;
using OniAgentMcp;

internal static class NativeBuildDispatchTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Delayed native construction remains dispatched with unknown acceptance", Delayed),
        ("Fresh observed construction retains the immediate construction result", Immediate),
        ("Known preflight rejection remains an error without an observation", Rejected),
        ("Native build exceptions cannot become a dispatch success", NativeFailure),
    };

    private static void Delayed()
    {
        int calls = 0, reads = 0;
        JObject construction = null;
        var result = NativeBuildDispatchResult.Run(() => calls++, () => { reads++; return construction; });
        Check(calls == 1 && reads == 1 && result.Value<string>("status") == "native_build_dispatched", "A delayed order was rejected or redispatched.");
        Check(result.Value<bool>("dispatched") && result.Value<bool>("acceptanceUnknown")
            && result.Value<bool>("readbackRequired") && !result.Value<bool>("observedConstruction")
            && result["object"].Type == JTokenType.Null, "Missing construction was presented as accepted.");
        construction = new JObject { ["objectRef"] = "later-blueprint" };
        Check(calls == 1 && !result.Value<bool>("observedConstruction"), "The immediate observation changed or created a second order.");
    }

    private static void Immediate()
    {
        int calls = 0;
        JObject construction = null;
        var result = NativeBuildDispatchResult.Run(() => { calls++; construction = new JObject { ["objectRef"] = "fresh-blueprint" }; }, () => construction);
        Check(calls == 1 && result.Value<string>("status") == "construction_queued"
            && result.Value<bool>("observedConstruction") && !result.Value<bool>("acceptanceUnknown")
            && !result.Value<bool>("readbackRequired") && result["object"].Value<string>("objectRef") == "fresh-blueprint",
            "An actual immediate blueprint lost its observed result.");
    }

    private static void Rejected()
    {
        var failure = new BridgeException("BUILD_UNAVAILABLE", "Materials unavailable.", false, false);
        int reads = 0;
        try { NativeBuildDispatchResult.Run(() => throw failure, () => { reads++; return null; }); }
        catch (BridgeException error)
        {
            Check(ReferenceEquals(error, failure) && error.Code == "BUILD_UNAVAILABLE"
                && error.OutcomeMayHaveChanged == false && reads == 0, "Known rejection was rewritten or observed as dispatched.");
            return;
        }
        throw new Exception("Known preflight rejection was hidden.");
    }

    private static void NativeFailure()
    {
        var failure = new InvalidOperationException("Native building callback failed.");
        int reads = 0;
        try { NativeBuildDispatchResult.Run(() => throw failure, () => { reads++; return null; }); }
        catch (InvalidOperationException error)
        {
            Check(ReferenceEquals(error, failure) && reads == 0, "Native failure became an unconfirmed successful dispatch.");
            return;
        }
        throw new Exception("Native exception was hidden.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
