using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OniAgentMcp;

// These tests link the production ledger and HTTP server without loading Unity or downloading a test framework.
// Negative deadlines deliberately model requests already expired, so no test sleeps or races a clock.
var tests = new (string Name, Action Run)[]
{
    ("A retried action executes once and returns the original result", RetryRunsOnce),
    ("Concurrent retries share one queued action", ConcurrentRetries),
    ("Reusing an ID for different arguments or method is rejected", ConflictingRequest),
    ("Arguments are snapshotted before the caller can change them", ArgumentsAreSnapshotted),
    ("Equivalent JSON object order is accepted as a retry", EquivalentArguments),
    ("An already expired queued request never executes", ExpiredDeadline),
    ("An HTTP timeout cancels a request that has not started", QueuedCancellation),
    ("An executing action cannot be cancelled by the HTTP timeout", ExecutingTimeout),
    ("Concurrent start and cancellation have exactly one winner", StartCancellationRace),
    ("Completed history is evicted at the configured capacity", CompletedHistoryEviction),
    ("In-flight history cannot be evicted to admit a new action", InFlightCapacity),
    ("Queue overload preserves admitted actions and accepts retries", QueueCapacity),
    ("Distinct actions leave the queue in admission order", FifoOrdering),
    ("Retries preserve the world generation from original admission", OriginalWorldGeneration),
    ("Screenshot callers receive data while retries receive a non-executing tombstone", ScreenshotTombstone),
    ("Request result lookups do not recursively retain old results", LookupTombstone),
    ("Large mutation responses preserve deduplication without retaining payloads", LargeMutationTombstone),
    ("Result retention has an exact serialized character boundary", ResultRetentionBoundary),
    ("Completion is final and tombstones preserve original error outcome", FinalCompletion),
};
tests = tests.Concat(HttpBridgeTests.Cases).Concat(ChatOperationsTests.Cases).Concat(UtilityPathContractTests.Cases).Concat(UtilityItemMatchingTests.Cases).Concat(NativeInputDispatchTests.Cases).Concat(NativeMoveToolDispatchTests.Cases).Concat(NativeMoveToolIlTests.Cases).Concat(NativeBuildDispatchTests.Cases).Concat(DupePolicyDispatchTests.Cases).Concat(GameplayPauseTests.Cases).Concat(BuildingEnabledDispatchTests.Cases).ToArray();

var failed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine("PASS " + test.Name);
    }
    catch (Exception error)
    {
        failed++;
        Console.Error.WriteLine("FAIL " + test.Name + ": " + error);
    }
}
Console.WriteLine($"{tests.Length - failed}/{tests.Length} bridge tests passed.");
return failed == 0 ? 0 : 1;

static void RetryRunsOnce()
{
    var ledger = new RequestLedger();
    var original = ledger.Submit("retry", "game.action", new JObject { ["cell"] = 123 }, 60000);
    var retry = ledger.Submit("retry", "game.action", new JObject { ["cell"] = 123 }, 100);
    Check(ReferenceEquals(original, retry), "A retry must preserve the admitted request and deadline.");
    Check(ReferenceEquals(ledger.Dequeue(), original), "Original was not queued.");
    Check(ledger.Dequeue() == null, "A retry added a second action to the queue.");
    Check(original.TryStart(), "Original action did not start.");
    Check(!retry.TryStart(), "A retry started the same action twice.");
    var result = new JObject { ["ok"] = true, ["data"] = new JObject { ["cell"] = 123 } };
    ledger.Complete(original, result);
    var completedRetry = ledger.Submit("retry", "game.action", new JObject { ["cell"] = 123 }, 100);
    Check(ReferenceEquals(completedRetry, original), "Completed retry lost the existing request.");
    Check(JToken.DeepEquals(completedRetry.Completion.Task.Result, result), "Completed result changed.");
    Check(!completedRetry.TryStart(), "Completed retry restarted the action.");
    Check(ledger.Dequeue() == null, "Completed retry was queued again.");
}

static void ConcurrentRetries()
{
    var ledger = new RequestLedger();
    var requests = new PendingRequest[128];
    Parallel.For(0, requests.Length, index => requests[index] = ledger.Submit("same", "game.action", new JObject { ["count"] = 2 }, 60000));
    Check(requests.All(item => ReferenceEquals(item, requests[0])), "Concurrent retries admitted multiple requests.");
    Check(ReferenceEquals(ledger.Dequeue(), requests[0]) && ledger.Dequeue() == null, "Concurrent retries added extra queue entries.");
}

static void ConflictingRequest()
{
    var ledger = new RequestLedger();
    var original = ledger.Submit("conflict", "game.action", new JObject { ["cell"] = 4 }, 60000);
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("conflict", "game.action", new JObject { ["cell"] = 5 }, 60000));
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("conflict", "game.other", new JObject { ["cell"] = 4 }, 60000));
    Check(ReferenceEquals(ledger.Find("conflict"), original), "Conflict replaced the original request.");
    Check(ReferenceEquals(ledger.Dequeue(), original) && ledger.Dequeue() == null, "Conflict changed the execution queue.");
}

static void ArgumentsAreSnapshotted()
{
    var ledger = new RequestLedger();
    var args = new JObject { ["position"] = new JObject { ["x"] = 1 }, ["cells"] = new JArray(10, 20) };
    var expected = (JObject)args.DeepClone();
    var request = ledger.Submit("snapshot", "game.action", args, 60000);
    args["position"]["x"] = 99;
    ((JArray)args["cells"]).Add(30);
    Check(JToken.DeepEquals(request.Args, expected), "Caller mutation changed an admitted action.");
    Check(ReferenceEquals(ledger.Submit("snapshot", "game.action", expected, 60000), request), "Original arguments no longer match.");
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("snapshot", "game.action", args, 60000));
}

static void EquivalentArguments()
{
    var ledger = new RequestLedger();
    var request = ledger.Submit("order", "game.action", JObject.Parse("{\"a\":1,\"b\":2}"), 60000);
    Check(ReferenceEquals(request, ledger.Submit("order", "game.action", JObject.Parse("{\"b\":2,\"a\":1}"), 60000)), "JSON object property order caused an ID conflict.");
}

static void ExpiredDeadline()
{
    var ledger = new RequestLedger();
    var request = ledger.Submit("expired", "game.action", new JObject(), -1);
    var executions = 0;
    var queued = ledger.Dequeue();
    if (queued.TryStart()) executions++;
    Check(executions == 0 && !request.Started, "Expired action executed.");
    Check(!request.TryStart(), "Expired action started on a later attempt.");
    Check(ledger.Dequeue() == null, "Queue did not remove the expired entry.");
}

static void QueuedCancellation()
{
    var request = new PendingRequest("cancelled", "game.action", new JObject(), 60000);
    Check(request.TryExpire(), "Queued action could not be cancelled.");
    Check(!request.TryExpire(), "Cancellation succeeded twice.");
    Check(!request.TryStart() && !request.Started, "Cancelled action could execute.");
}

static void ExecutingTimeout()
{
    var request = new PendingRequest("executing", "game.action", new JObject(), 60000);
    Check(request.TryStart() && request.Started, "Action did not begin.");
    Check(!request.TryExpire(), "HTTP timeout falsely cancelled an executing action.");
    Check(!request.Completion.Task.IsCompleted, "HTTP timeout fabricated a completed execution result.");
    var result = new JObject { ["ok"] = true };
    request.Finish(result);
    Check(request.Started && request.Completion.Task.IsCompletedSuccessfully, "Finished action lost its execution state.");
    Check(JToken.DeepEquals(request.Completion.Task.Result, result), "Final execution result was lost.");
    Check(!request.TryExpire() && !request.TryStart(), "Finished action changed to executable or expired.");
}

static void StartCancellationRace()
{
    for (var iteration = 0; iteration < 200; iteration++)
    {
        var request = new PendingRequest("race", "game.action", new JObject(), 60000);
        var started = false;
        var expired = false;
        Parallel.Invoke(() => started = request.TryStart(), () => expired = request.TryExpire());
        Check(started != expired, "Start and cancellation must have exactly one winner.");
        Check(request.Started == started, "Recorded execution state disagrees with the winner.");
        Check(!request.TryStart() && !request.TryExpire(), "Request state could be claimed again.");
    }
}

static void CompletedHistoryEviction()
{
    var ledger = new RequestLedger(3);
    for (var index = 0; index < 4; index++)
    {
        var request = ledger.Submit("done-" + index, "game.action", new JObject(), 60000);
        Check(ReferenceEquals(ledger.Dequeue(), request) && request.TryStart(), "Action did not start.");
        ledger.Complete(request, new JObject { ["index"] = index });
    }
    Check(ledger.Find("done-0") == null, "Completed history exceeded capacity.");
    for (var index = 1; index < 4; index++) Check(ledger.Find("done-" + index) != null, "Recent completed result was evicted too soon.");
    Check(ledger.Dequeue() == null, "Completed history occupied the execution queue.");
}

static void InFlightCapacity()
{
    var ledger = new RequestLedger(2);
    var active = ledger.Submit("active", "game.action", new JObject(), 60000);
    Check(ReferenceEquals(ledger.Dequeue(), active) && active.TryStart(), "Action did not start.");
    var queued = ledger.Submit("queued", "game.action", new JObject(), 60000);
    ThrowsCode("BUSY", () => ledger.Submit("overflow", "game.action", new JObject(), 60000));
    Check(ledger.Find("overflow") == null, "Rejected action remained in history.");
    Check(ReferenceEquals(ledger.Find("active"), active) && ReferenceEquals(ledger.Find("queued"), queued), "Overload evicted an unresolved action.");
    Check(ReferenceEquals(ledger.Submit("active", "game.action", new JObject(), 60000), active), "Overload rejected an existing retry.");
    ledger.Complete(active, new JObject { ["ok"] = true });
    var admitted = ledger.Submit("new", "game.action", new JObject(), 60000);
    Check(ledger.Find("active") == null && ReferenceEquals(ledger.Find("queued"), queued), "Completed eviction removed unresolved history.");
    Check(ReferenceEquals(ledger.Dequeue(), queued) && ReferenceEquals(ledger.Dequeue(), admitted) && ledger.Dequeue() == null, "Capacity recovery changed queue order.");
}

static void QueueCapacity()
{
    var ledger = new RequestLedger();
    var admitted = Enumerable.Range(0, 64).Select(index => ledger.Submit("queue-" + index, "game.action", new JObject(), 60000)).ToArray();
    ThrowsCode("BUSY", () => ledger.Submit("rejected", "game.action", new JObject(), 60000));
    Check(ledger.Find("rejected") == null, "Rejected overload request entered history.");
    Check(ReferenceEquals(ledger.Submit("queue-0", "game.action", new JObject(), 60000), admitted[0]), "Full queue rejected a retry.");
    Check(ReferenceEquals(ledger.Dequeue(), admitted[0]), "Overload replaced the first action.");
    var recovered = ledger.Submit("recovered", "game.action", new JObject(), 60000);
    for (var index = 1; index < admitted.Length; index++) Check(ReferenceEquals(ledger.Dequeue(), admitted[index]), "Overload changed admitted action order.");
    Check(ReferenceEquals(ledger.Dequeue(), recovered) && ledger.Dequeue() == null, "Capacity recovery added or dropped actions.");
}

static void FifoOrdering()
{
    var ledger = new RequestLedger();
    var requests = Enumerable.Range(0, 8).Select(index => ledger.Submit(index.ToString(), "game.action", new JObject { ["sequence"] = index }, 60000)).ToArray();
    foreach (var expected in requests) Check(ReferenceEquals(expected, ledger.Dequeue()), "Actions executed out of admission order.");
    Check(ledger.Dequeue() == null, "Queue did not drain.");
}

static void OriginalWorldGeneration()
{
    var ledger = new RequestLedger();
    var request = ledger.Submit("generation", "game.action", new JObject(), 60000, 7);
    Check(request.ExpectedWorldGeneration == 7, "Admission did not capture the generation.");
    var retry = ledger.Submit("generation", "game.action", new JObject(), 60000, 8);
    Check(ReferenceEquals(retry, request) && retry.ExpectedWorldGeneration == 7, "Retry rebound an old action to a new world.");
    var unspecified = new PendingRequest("optional", "session.status", new JObject(), 60000);
    Check(unspecified.ExpectedWorldGeneration == null, "Unscoped requests require an optional generation.");
}

static void ScreenshotTombstone()
{
    var ledger = new RequestLedger();
    var args = new JObject { ["maxWidth"] = 1920 };
    var original = ledger.Submit("image", "ui.screenshot", args, 60000, 4);
    Check(ReferenceEquals(ledger.Dequeue(), original) && original.TryStart(), "Screenshot did not start.");
    var result = new JObject {
        ["id"] = original.Id, ["ok"] = true, ["sessionId"] = "session", ["worldGeneration"] = 4,
        ["data"] = new JObject { ["base64"] = new string('a', 100000) }
    };
    ledger.Complete(original, result);
    Check(ReferenceEquals(original.Completion.Task.Result, result), "Original screenshot caller lost image data.");
    var retry = ledger.Submit("image", "ui.screenshot", args, 60000, 5);
    Check(!ReferenceEquals(retry, original), "History still holds the original image response.");
    AssertTombstone(retry, "true", true);
    Check(retry.ExpectedWorldGeneration == 4 && retry.Started, "Tombstone lost the original execution generation or state.");
    Check(retry.Completion.Task.Result.Value<string>("sessionId") == "session" && retry.Completion.Task.Result.Value<int>("worldGeneration") == 4, "Tombstone lost original response scope.");
    Check(ledger.Dequeue() == null, "Screenshot retry enqueued another capture.");
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("image", "ui.screenshot", new JObject { ["maxWidth"] = 1280 }, 60000));
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("image", "game.action", args, 60000));
}

static void LookupTombstone()
{
    var ledger = new RequestLedger();
    var request = ledger.Submit("lookup", "system.request_result", new JObject { ["id"] = "old" }, 60000);
    Check(ReferenceEquals(ledger.Dequeue(), request) && request.TryStart(), "Lookup did not start.");
    var result = new JObject { ["ok"] = true, ["data"] = new JObject { ["result"] = new JObject { ["ok"] = true } } };
    ledger.Complete(request, result);
    Check(ReferenceEquals(request.Completion.Task.Result, result), "Original lookup caller lost result.");
    var retained = ledger.Find("lookup");
    AssertTombstone(retained, "true", true);
    Check(retained.Completion.Task.Result["data"] == null, "History retains nested lookup results.");
}

static void LargeMutationTombstone()
{
    var ledger = new RequestLedger(2);
    var request = ledger.Submit("large-action", "game.action", new JObject { ["cell"] = 1 }, 60000);
    Check(ReferenceEquals(ledger.Dequeue(), request) && request.TryStart(), "Mutation did not start.");
    var result = new JObject { ["ok"] = true, ["data"] = new string('z', RequestLedger.MaxRetainedResultCharacters) };
    ledger.Complete(request, result);
    Check(ReferenceEquals(request.Completion.Task.Result, result), "Original caller lost mutation result.");
    var retry = ledger.Submit("large-action", "game.action", new JObject { ["cell"] = 1 }, 60000);
    AssertTombstone(retry, "true", true);
    Check(ledger.Dequeue() == null, "Large response caused a mutation replay.");
    ThrowsCode("REQUEST_ID_CONFLICT", () => ledger.Submit("large-action", "game.action", new JObject { ["cell"] = 2 }, 60000));
    for (var index = 0; index < 2; index++)
    {
        var next = ledger.Submit("next-" + index, "session.status", new JObject(), 60000);
        Check(ReferenceEquals(ledger.Dequeue(), next) && next.TryStart(), "New request did not start.");
        ledger.Complete(next, new JObject { ["ok"] = true });
    }
    Check(ledger.Find("large-action") == null, "Completed tombstone could not be evicted at capacity.");
}

static void ResultRetentionBoundary()
{
    var ledger = new RequestLedger();
    var result = new JObject { ["ok"] = true, ["data"] = "" };
    int emptyLength = result.ToString(Formatting.None).Length;
    result["data"] = new string('x', RequestLedger.MaxRetainedResultCharacters - emptyLength);
    Check(result.ToString(Formatting.None).Length == RequestLedger.MaxRetainedResultCharacters, "Boundary fixture is wrong.");
    var exact = ledger.Submit("exact", "state.read", new JObject(), 60000);
    Check(ReferenceEquals(ledger.Dequeue(), exact) && exact.TryStart(), "Boundary request did not start.");
    ledger.Complete(exact, result);
    Check(ReferenceEquals(ledger.Find("exact"), exact), "Within-budget response was dropped.");
    var over = ledger.Submit("over", "state.read", new JObject(), 60000);
    Check(ReferenceEquals(ledger.Dequeue(), over) && over.TryStart(), "Over-budget request did not start.");
    var larger = (JObject)result.DeepClone();
    larger["data"] = larger.Value<string>("data") + "x";
    ledger.Complete(over, larger);
    AssertTombstone(ledger.Find("over"), "true", true);
}

static void FinalCompletion()
{
    var ledger = new RequestLedger();
    var request = ledger.Submit("failed-image", "ui.screenshot", new JObject(), 60000);
    Check(ReferenceEquals(ledger.Dequeue(), request) && request.TryStart(), "Request did not start.");
    var first = new JObject { ["ok"] = false, ["error"] = new JObject { ["code"] = "CANCELLED", ["outcomeMayHaveChanged"] = false } };
    ledger.Complete(request, first);
    var retained = ledger.Find("failed-image");
    AssertTombstone(retained, "false", false);
    ledger.Complete(request, new JObject { ["ok"] = true, ["data"] = "late completion" });
    Check(ReferenceEquals(request.Completion.Task.Result, first), "Second completion replaced the caller result.");
    Check(ReferenceEquals(ledger.Find("failed-image"), retained), "Second completion replaced the retained outcome.");
}

static void AssertTombstone(PendingRequest request, string originalOk, bool originalOutcome)
{
    Check(request != null && request.Completion.Task.IsCompletedSuccessfully, "Tombstone is not completed.");
    var result = request.Completion.Task.Result;
    Check(result.Value<bool>("ok") == false && result["error"].Value<string>("code") == "RESULT_NOT_RETAINED", "Tombstone did not report a missing retained response.");
    Check(result["error"].Value<string>("message").Contains("ok=" + originalOk), "Tombstone lost the original success status.");
    Check(result["error"].Value<bool>("outcomeMayHaveChanged") == originalOutcome, "Tombstone lost the original outcome status.");
    Check(result["data"] == null && result.ToString(Formatting.None).Length < 1024, "Tombstone retains response payload.");
    Check(!request.TryStart() && !request.TryExpire(), "Tombstone can execute or change state.");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void ThrowsCode(string code, Action action)
{
    try { action(); }
    catch (BridgeException error)
    {
        Check(error.Code == code, $"Expected {code}, received {error.Code}.");
        return;
    }
    throw new InvalidOperationException("Expected bridge error " + code + ".");
}
