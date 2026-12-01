using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    public sealed class BridgeServer : IDisposable
    {
        private const int MaxBodyBytes = 1024 * 1024;
        private readonly RequestLedger ledger;
        private readonly HttpListener listener = new HttpListener();
        private readonly SemaphoreSlim slots = new SemaphoreSlim(16, 16);
        private readonly string token;
        private readonly string url;
        private string runtimePath;
        private int disposed;

        public BridgeServer(RequestLedger ledger, int port)
        {
            this.ledger = ledger;
            url = "http://127.0.0.1:" + port;
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            token = Convert.ToBase64String(bytes);
            listener.Prefixes.Add(url + "/");
        }

        public void Start(string path)
        {
            listener.Start();
            runtimePath = path;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var json = new JObject {
                ["url"] = url, ["token"] = token, ["sessionId"] = BridgeRuntime.SessionId,
                ["protocolVersion"] = 1, ["processId"] = System.Diagnostics.Process.GetCurrentProcess().Id
            };
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                RestrictFile(temporary);
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(json.ToString(Formatting.Indented));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
            Task.Run(AcceptLoop);
        }

        private async Task AcceptLoop()
        {
            while (Volatile.Read(ref disposed) == 0)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync().ConfigureAwait(false); }
                catch (Exception) when (Volatile.Read(ref disposed) != 0) { break; }
                if (!slots.Wait(0))
                {
                    await Reply(context, 503, BridgeRuntime.Error(null, "BUSY", "Too many concurrent requests.", false)).ConfigureAwait(false);
                    continue;
                }
                _ = HandleAndRelease(context);
            }
        }

        private async Task HandleAndRelease(HttpListenerContext context)
        {
            try { await Handle(context).ConfigureAwait(false); }
            catch (Exception) { try { context.Response.Abort(); } catch { } }
            finally { slots.Release(); }
        }

        private async Task Handle(HttpListenerContext context)
        {
            var incoming = context.Request;
            if (incoming.HttpMethod != "POST" || incoming.Url.AbsolutePath != "/call")
            {
                await Reply(context, 404, BridgeRuntime.Error(null, "NOT_FOUND", "Use POST /call.", false)); return;
            }
            if (!string.IsNullOrEmpty(incoming.Headers["Origin"]) || !TokenEquals(incoming.Headers["Authorization"], "Bearer " + token))
            {
                await Reply(context, 401, BridgeRuntime.Error(null, "UNAUTHORIZED", "A valid local runtime credential is required.", false)); return;
            }
            string id = null;
            try
            {
                if (incoming.ContentLength64 > MaxBodyBytes) throw new BridgeException("REQUEST_TOO_LARGE", "Request body exceeds 1 MiB.");
                using var memory = new MemoryStream();
                var buffer = new byte[8192];
                while (true)
                {
                    var readTask = incoming.InputStream.ReadAsync(buffer, 0, buffer.Length);
                    if (await Task.WhenAny(readTask, Task.Delay(5000)) != readTask)
                        throw new BridgeException("INVALID_REQUEST", "Request body timed out.");
                    var read = await readTask;
                    if (read == 0) break;
                    if (memory.Length + read > MaxBodyBytes) throw new BridgeException("REQUEST_TOO_LARGE", "Request body exceeds 1 MiB.");
                    memory.Write(buffer, 0, read);
                }
                JObject body;
                using (var reader = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(memory.ToArray()))) { MaxDepth = 32 })
                    body = JObject.Load(reader);
                if (body["id"]?.Type != JTokenType.String || body["method"]?.Type != JTokenType.String)
                    throw new BridgeException("INVALID_REQUEST", "id and method must be strings.");
                id = body.Value<string>("id");
                var method = body.Value<string>("method");
                if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || string.IsNullOrWhiteSpace(method) || method.Length > 128)
                    throw new BridgeException("INVALID_REQUEST", "id and method must be nonempty and at most 128 characters.");
                if (body["args"] != null && body["args"].Type != JTokenType.Object)
                    throw new BridgeException("INVALID_REQUEST", "args must be an object.");
                if (body["timeoutMs"] != null && body["timeoutMs"].Type != JTokenType.Integer)
                    throw new BridgeException("INVALID_REQUEST", "timeoutMs must be an integer.");
                var timeout = body.Value<int?>("timeoutMs") ?? 10000;
                if (timeout < 100 || timeout > 30000) throw new BridgeException("INVALID_REQUEST", "timeoutMs must be 100..30000.");
                var args = (JObject)body["args"] ?? new JObject();
                if (args["expectedWorldGeneration"] != null && args["expectedWorldGeneration"].Type != JTokenType.Integer)
                    throw new BridgeException("INVALID_REQUEST", "expectedWorldGeneration must be an integer.");
                int generation = args.Value<int?>("expectedWorldGeneration") ?? BridgeRuntime.WorldGeneration;
                var pending = ledger.Submit(id, method, args, timeout, generation);
                if (await Task.WhenAny(pending.Completion.Task, Task.Delay(timeout)) == pending.Completion.Task)
                    await Reply(context, 200, await pending.Completion.Task);
                else
                {
                    bool expired = pending.TryExpire();
                    var result = BridgeRuntime.Error(id, expired ? "EXPIRED" : "TIMEOUT",
                        expired ? "Request expired before execution; no action was performed." : "Request may have started. Query system.request_result or read current state before deciding what to do next.", !expired);
                    if (expired) pending.Completion.TrySetResult(result);
                    await Reply(context, 200, result);
                }
            }
            catch (Exception error)
            {
                await Reply(context, 400, BridgeRuntime.Error(id, (error as BridgeException)?.Code ?? "INVALID_REQUEST", error.Message, false));
            }
        }

        private static async Task Reply(HttpListenerContext context, int status, JObject body)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            }
            finally { context.Response.Close(); }
        }

        private static bool TokenEquals(string a, string b)
        {
            if (a == null || a.Length != b.Length) return false;
            int difference = 0;
            for (int i = 0; i < a.Length; i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }

        private static void RestrictFile(string path)
        {
            if (Environment.OSVersion.Platform == PlatformID.Unix || Environment.OSVersion.Platform == PlatformID.MacOSX)
            {
                if (chmod(path, 384) != 0) throw new IOException("Could not restrict runtime credential permissions.");
            }
        }

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern int chmod(string pathname, int mode);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            listener.Close();
            try
            {
                if (runtimePath != null && File.Exists(runtimePath))
                {
                    var current = JObject.Parse(File.ReadAllText(runtimePath));
                    if (current.Value<string>("sessionId") == BridgeRuntime.SessionId &&
                        current.Value<string>("url") == url && TokenEquals(current.Value<string>("token"), token))
                        File.Delete(runtimePath);
                }
            }
            catch { }
        }
    }
}
