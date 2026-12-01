using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public sealed class BridgeRuntime : MonoBehaviour
    {
        public static string SessionId { get; private set; } = Guid.NewGuid().ToString("N");
        public static int WorldGeneration { get; private set; }
        private readonly RequestLedger ledger = new RequestLedger();
        private BridgeServer server;
        private Game lastGame;
        private bool busy;
        private Coroutine screenshotRoutine;
        private PendingRequest screenshotPending;
        private string runtimePath;

        private void Awake()
        {
            try
            {
                var configured = Environment.GetEnvironmentVariable("ONI_MCP_RUNTIME");
                runtimePath = string.IsNullOrWhiteSpace(configured)
                    ? Path.Combine(Application.persistentDataPath, "oni-mcp", "runtime.json")
                    : Path.GetFullPath(configured);
                var portText = Environment.GetEnvironmentVariable("ONI_MCP_PORT") ?? "8790";
                if (!int.TryParse(portText, out var port) || port < 1024 || port > 65535)
                    throw new InvalidOperationException("ONI_MCP_PORT must be between 1024 and 65535.");
                server = new BridgeServer(ledger, port);
                server.Start(runtimePath);
                Debug.Log("[OniAgentMcp] Ready; connection file: " + runtimePath);
            }
            catch (Exception error)
            {
                Debug.LogError("[OniAgentMcp] Bridge startup failed: " + error.Message);
                server?.Dispose(); server = null;
            }
        }

        private void Update()
        {
            if (!ReferenceEquals(lastGame, Game.Instance))
            {
                lastGame = Game.Instance;
                WorldGeneration++;
            }
            // Unity can stop rendering while minimized; do not let an end-of-frame
            // screenshot permanently block otherwise available game operations.
            if (busy && screenshotPending != null && System.DateTime.UtcNow >= screenshotPending.Deadline)
            {
                if (screenshotRoutine != null) StopCoroutine(screenshotRoutine);
                screenshotPending.TryExpire();
                screenshotPending.Completion.TrySetResult(Error(screenshotPending.Id, "EXPIRED", "No rendered frame arrived before the screenshot deadline.", false));
                screenshotPending = null;
                screenshotRoutine = null;
                busy = false;
            }
            if (server == null || busy) return;
            var request = ledger.Dequeue();
            if (request == null) return;
            if (request.Method == "ui.screenshot")
            {
                busy = true;
                screenshotPending = request;
                screenshotRoutine = StartCoroutine(AtEndOfFrame(request));
            }
            else Execute(request);
        }

        private IEnumerator AtEndOfFrame(PendingRequest request)
        {
            yield return new WaitForEndOfFrame();
            Execute(request);
            screenshotPending = null;
            screenshotRoutine = null;
            busy = false;
        }

        private void Execute(PendingRequest request)
        {
            if (!request.TryStart())
            {
                request.Completion.TrySetResult(Error(request.Id, "EXPIRED", "Request expired before execution; no action was performed.", false));
                return;
            }
            if (request.ExpectedWorldGeneration.HasValue && request.ExpectedWorldGeneration.Value != WorldGeneration)
            {
                ledger.Complete(request, Error(request.Id, "WORLD_CHANGED", "World changed since the request was prepared. Re-read the current state before acting.", false));
                return;
            }
            try
            {
                var data = Route(request.Method, request.Args);
                ledger.Complete(request, new JObject {
                    ["id"] = request.Id, ["ok"] = true, ["sessionId"] = SessionId,
                    ["worldGeneration"] = WorldGeneration, ["data"] = data
                });
            }
            catch (Exception error)
            {
                var cause = error is System.Reflection.TargetInvocationException && error.InnerException != null ? error.InnerException : error;
                if (!(cause is BridgeException) || cause.InnerException != null)
                    Debug.LogWarning("[OniAgentMcp] Operation " + request.Method + " failed: " + cause);
                var bridgeError = cause as BridgeException;
                var response = Error(request.Id, bridgeError?.Code ?? "GAME_ERROR", cause.Message, bridgeError?.OutcomeMayHaveChanged ?? true);
                if (bridgeError?.Retryable != null) response["error"]["retryable"] = bridgeError.Retryable.Value;
                ledger.Complete(request, response);
            }
        }

        private JObject Route(string method, JObject args)
        {
            if (method == "session.status") return new JObject {
                ["gameLoaded"] = Game.Instance != null, ["sessionId"] = SessionId,
                ["worldGeneration"] = WorldGeneration, ["unityVersion"] = Application.unityVersion,
                ["platform"] = Application.platform.ToString(), ["persistentDataPath"] = Application.persistentDataPath,
                ["version"] = "0.2.4", ["executionThread"] = "Unity main thread"
            };
            if (method == "system.capabilities") return new JObject {
                ["version"] = "0.2.4", ["session"] = new JArray("session.status", "system.capabilities", "system.request_result"),
                ["ui"] = UiOperations.Capabilities(), ["game"] = GameOperations.Capabilities(),
                ["building"] = BuildingOperations.Capabilities(),
                ["dupe"] = DupeOperations.Capabilities(),
                ["chat"] = ChatOperations.Capabilities(),
                ["semantics"] = new JObject {
                    ["deduplicationWindow"] = "last 256 requests in this process; older IDs may be evicted. Screenshots and large results retain only a receipt, without replay.",
                    ["worldPrecondition"] = "All queued calls are bound to the world generation at admission. Optionally pass args.expectedWorldGeneration from your observation to reject plans for a different world.",
                    ["timeout"] = "Expired queued actions do not run; started actions may have changed state. Read back; never blindly replay.",
                    ["control"] = "Single main-thread executor. Multi-step sequences require one coordinating agent.",
                    ["coverage"] = "Implemented primitives; full-game, DLC and mod coverage requires scenario validation."
                }
            };
            if (method == "system.request_result")
            {
                var id = args.Value<string>("id");
                if (string.IsNullOrEmpty(id)) throw new BridgeException("INVALID_ARGUMENT", "id is required.");
                var pending = ledger.Find(id);
                if (pending == null) throw new BridgeException("UNKNOWN_REQUEST", "Unknown or evicted request ID; read current game state.");
                return new JObject {
                    ["id"] = id, ["complete"] = pending.Completion.Task.IsCompleted,
                    ["started"] = pending.Started,
                    ["result"] = pending.Completion.Task.IsCompleted ? pending.Completion.Task.Result.DeepClone() : null
                };
            }
            if (method.StartsWith("chat.", StringComparison.Ordinal)) return ChatOperations.Execute(method, args);
            if (method.StartsWith("ui.", StringComparison.Ordinal)) return UiOperations.Execute(method, args);
            if (method.StartsWith("building.", StringComparison.Ordinal)) return BuildingOperations.Execute(method, args);
            if (method.StartsWith("dupe.", StringComparison.Ordinal)) return DupeOperations.Execute(method, args);
            if (method.StartsWith("state.", StringComparison.Ordinal) || method.StartsWith("game.", StringComparison.Ordinal))
                return GameOperations.Execute(method, args);
            throw new BridgeException("UNKNOWN_METHOD", "Unknown method. Call system.capabilities to discover supported operations.");
        }

        public static void RequireWorld()
        {
            if (Game.Instance == null || Grid.WidthInCells <= 0)
                throw new BridgeException("NO_WORLD", "Load a colony before using this operation.");
        }

        public static JObject Error(string id, string code, string message, bool outcomeMayHaveChanged) => new JObject {
            ["id"] = id, ["ok"] = false, ["sessionId"] = SessionId, ["worldGeneration"] = WorldGeneration,
            ["error"] = new JObject { ["code"] = code, ["message"] = message, ["outcomeMayHaveChanged"] = outcomeMayHaveChanged }
        };

        private void OnApplicationQuit() { server?.Dispose(); }
        private void OnDestroy() { server?.Dispose(); }
    }
}
