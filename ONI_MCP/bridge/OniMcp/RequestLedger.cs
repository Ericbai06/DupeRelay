using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    // Independent of Unity so expiry, de-duplication and overload are executable in tests.
    public sealed class PendingRequest
    {
        public readonly string Id;
        public readonly string Method;
        public readonly JObject Args;
        public readonly System.DateTime Deadline;
        public readonly int? ExpectedWorldGeneration;
        public readonly TaskCompletionSource<JObject> Completion = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int state; // 0 queued, 1 executing, 2 terminal, 3 expired before execution
        public bool Started => Volatile.Read(ref state) == 1 || Volatile.Read(ref state) == 2;

        public PendingRequest(string id, string method, JObject args, int timeoutMs, int? expectedWorldGeneration = null)
        {
            Id = id; Method = method; Args = (JObject)args.DeepClone();
            Deadline = System.DateTime.UtcNow.AddMilliseconds(timeoutMs);
            ExpectedWorldGeneration = expectedWorldGeneration;
        }

        // Preserve identity and immutable admitted arguments without retaining the original response.
        internal PendingRequest(PendingRequest original, JObject retainedResult)
        {
            Id = original.Id; Method = original.Method; Args = original.Args;
            Deadline = original.Deadline; ExpectedWorldGeneration = original.ExpectedWorldGeneration;
            state = original.Started ? 2 : 3;
            Completion.TrySetResult(retainedResult);
        }

        public bool TryStart()
        {
            if (System.DateTime.UtcNow >= Deadline) { TryExpire(); return false; }
            return Interlocked.CompareExchange(ref state, 1, 0) == 0;
        }

        public bool TryExpire() => Interlocked.CompareExchange(ref state, 3, 0) == 0;
        public void Finish(JObject result)
        {
            Interlocked.CompareExchange(ref state, 2, 1);
            Completion.TrySetResult(result);
        }
    }

    public sealed class RequestLedger
    {
        public const int MaxRetainedResultCharacters = 32768;
        private readonly object gate = new object();
        private readonly Dictionary<string, PendingRequest> records = new Dictionary<string, PendingRequest>();
        private readonly Queue<PendingRequest> queue = new Queue<PendingRequest>();
        private readonly Queue<string> order = new Queue<string>();
        private readonly int capacity;
        public RequestLedger(int capacity = 256) { this.capacity = capacity; }

        public PendingRequest Submit(string id, string method, JObject args, int timeoutMs, int? expectedWorldGeneration = null)
        {
            lock (gate)
            {
                if (records.TryGetValue(id, out var existing))
                {
                    if (existing.Method != method || !JToken.DeepEquals(existing.Args, args))
                        throw new BridgeException("REQUEST_ID_CONFLICT", "This request ID already refers to different arguments.");
                    return existing;
                }
                while (records.Count >= capacity && order.Count > 0)
                {
                    var oldest = order.Peek();
                    if (!records[oldest].Completion.Task.IsCompleted)
                        throw new BridgeException("BUSY", "Request ledger is full. Read back state before submitting more actions.");
                    order.Dequeue(); records.Remove(oldest);
                }
                if (queue.Count >= 64) throw new BridgeException("BUSY", "Main-thread request queue is full.");
                var request = new PendingRequest(id, method, args, timeoutMs, expectedWorldGeneration);
                records.Add(id, request); order.Enqueue(id); queue.Enqueue(request);
                return request;
            }
        }

        public void Complete(PendingRequest request, JObject result)
        {
            lock (gate)
            {
                // An expiration or earlier completion is final, including the response retained for retries.
                if (request.Completion.Task.IsCompleted) return;
                bool omitResponse = request.Method == "ui.screenshot" || request.Method == "system.request_result" ||
                    result.ToString(Formatting.None).Length > MaxRetainedResultCharacters;
                if (omitResponse && records.TryGetValue(request.Id, out var tracked) && ReferenceEquals(tracked, request))
                    records[request.Id] = new PendingRequest(request, ResultNotRetained(request, result));
                request.Finish(result);
            }
        }

        private static JObject ResultNotRetained(PendingRequest request, JObject original)
        {
            var okToken = original["ok"];
            string ok = okToken?.Type == JTokenType.Boolean ? (okToken.Value<bool>() ? "true" : "false") : "unknown";
            var outcomeToken = (original["error"] as JObject)?["outcomeMayHaveChanged"];
            bool outcome = outcomeToken?.Type == JTokenType.Boolean ? outcomeToken.Value<bool>() : request.Started;
            return new JObject {
                ["id"] = request.Id, ["ok"] = false,
                ["sessionId"] = original["sessionId"]?.DeepClone(),
                ["worldGeneration"] = original["worldGeneration"]?.DeepClone(),
                ["error"] = new JObject {
                    ["code"] = "RESULT_NOT_RETAINED",
                    ["message"] = "The original request completed (ok=" + ok + ", outcomeMayHaveChanged=" + (outcome ? "true" : "false") +
                        "). Its response was not retained; this ID will not execute again. Read current state or submit a new read request.",
                    ["outcomeMayHaveChanged"] = outcome
                }
            };
        }

        public PendingRequest Dequeue()
        {
            lock (gate) { return queue.Count == 0 ? null : queue.Dequeue(); }
        }

        public PendingRequest Find(string id)
        {
            lock (gate) { return records.TryGetValue(id, out var result) ? result : null; }
        }
    }
}
