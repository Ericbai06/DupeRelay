using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OniAgentMcp;

internal static class HttpBridgeTests
{
    public static IEnumerable<(string Name, Action Run)> Cases => new (string, Action)[]
    {
        ("HTTP rejects missing/wrong credentials and browser origins before admission", () => Authentication().GetAwaiter().GetResult()),
        ("HTTP routes reject unsupported paths and verbs without admission", () => RouteValidation().GetAwaiter().GetResult()),
        ("HTTP valid calls receive actual ledger completion and cached retries", () => CompletedResponse().GetAwaiter().GetResult()),
        ("HTTP expired queued calls cannot execute or requeue on retry", () => ExpiredQueuedRequest().GetAwaiter().GetResult()),
        ("HTTP captures current or explicit world generation at admission", () => GenerationCapture().GetAwaiter().GetResult()),
        ("HTTP rejects invalid generation and timeout arguments before admission", () => ArgumentValidation().GetAwaiter().GetResult()),
        ("HTTP conflicting request IDs never create a second action", () => ConflictingId().GetAwaiter().GetResult()),
        ("HTTP rejects known-length bodies larger than 1 MiB", () => OversizedBody().GetAwaiter().GetResult()),
        ("HTTP rejects chunked bodies larger than 1 MiB", () => OversizedChunkedBody().GetAwaiter().GetResult()),
        ("HTTP runtime credentials have private Unix permissions", CredentialFile),
        ("HTTP shutdown deletes its runtime file and preserves foreign sessions", DisposeOwnership),
        ("HTTP shutdown preserves replacement credentials in the same process session", DisposeSameSessionReplacement),
    };

    private static async Task Authentication()
    {
        using var fixture = new Fixture();
        foreach (var options in new (bool Authenticate, string Authorization, string Origin)[] { (false, null, null), (true, "Bearer wrong-token", null), (true, null, "https://example.invalid") })
        {
            var response = await fixture.Call(Body("unauthorized"), options.Authenticate, options.Authorization, options.Origin);
            AssertError(response, HttpStatusCode.Unauthorized, "UNAUTHORIZED");
            Check(fixture.Ledger.Find("unauthorized") == null && fixture.Ledger.Dequeue() == null, "Unauthorized request entered the ledger.");
        }
    }

    private static async Task RouteValidation()
    {
        using var fixture = new Fixture();
        AssertError(await fixture.Send("{}", path: "/unknown"), HttpStatusCode.NotFound, "NOT_FOUND");
        AssertError(await fixture.Send("{}", method: HttpMethod.Get), HttpStatusCode.NotFound, "NOT_FOUND");
        Check(fixture.Ledger.Dequeue() == null, "Unsupported HTTP route queued an action.");
    }

    private static async Task CompletedResponse()
    {
        using var fixture = new Fixture();
        var body = Body("complete", new JObject { ["cell"] = 123 });
        var responseTask = fixture.Call(body);
        var request = await fixture.WaitForQueuedRequest();
        Check(request.Id == "complete" && request.Args.Value<int>("cell") == 123 && request.TryStart(), "HTTP did not admit the intended action.");
        var result = Success(request.Id, new JObject { ["completed"] = true });
        fixture.Ledger.Complete(request, result);
        var response = await responseTask;
        Check(response.Status == HttpStatusCode.OK && JToken.DeepEquals(response.Body, result), "HTTP caller did not receive the full completion response.");
        Check(response.CacheControl == "no-store", "Response can be cached with local game state.");
        var retry = await fixture.Call(body);
        Check(JToken.DeepEquals(retry.Body, result) && fixture.Ledger.Dequeue() == null, "Completed HTTP retry replayed the action or lost its result.");
    }

    private static async Task ExpiredQueuedRequest()
    {
        using var fixture = new Fixture();
        var body = Body("expired-http");
        body["timeoutMs"] = 100;
        var response = await fixture.Call(body);
        AssertError(response, HttpStatusCode.OK, "EXPIRED");
        Check(response.Body["error"].Value<bool>("outcomeMayHaveChanged") == false, "Queued expiration falsely reports a possible mutation.");
        var request = fixture.Ledger.Dequeue();
        Check(request != null && request.Id == "expired-http" && !request.Started && !request.TryStart(), "Expired HTTP request can still execute.");
        AssertError(await fixture.Call(body), HttpStatusCode.OK, "EXPIRED");
        Check(fixture.Ledger.Dequeue() == null, "Expired retry queued another action.");
    }

    private static async Task GenerationCapture()
    {
        using var fixture = new Fixture();
        BridgeRuntime.WorldGeneration = 17;
        var currentCall = fixture.Call(Body("generation-current"));
        var current = await fixture.WaitForQueuedRequest();
        Check(current.ExpectedWorldGeneration == 17, "HTTP admission failed to capture current world generation.");
        BridgeRuntime.WorldGeneration = 18;
        Check(current.ExpectedWorldGeneration == 17, "Admitted request changed with current world generation.");
        Check(current.TryStart(), "Generation test request could not start.");
        fixture.Ledger.Complete(current, Success(current.Id));
        await currentCall;

        var explicitCall = fixture.Call(Body("generation-explicit", new JObject { ["expectedWorldGeneration"] = 9 }));
        var explicitRequest = await fixture.WaitForQueuedRequest();
        Check(explicitRequest.ExpectedWorldGeneration == 9 && explicitRequest.Args.Value<int>("expectedWorldGeneration") == 9, "Explicit generation was replaced by the current generation.");
        Check(explicitRequest.TryStart(), "Explicit generation test request could not start.");
        fixture.Ledger.Complete(explicitRequest, Success(explicitRequest.Id));
        await explicitCall;
    }

    private static async Task ArgumentValidation()
    {
        using var fixture = new Fixture();
        var invalidGeneration = Body("invalid-generation", new JObject { ["expectedWorldGeneration"] = "9" });
        AssertError(await fixture.Call(invalidGeneration), HttpStatusCode.BadRequest, "INVALID_REQUEST");
        var invalidTimeout = Body("invalid-timeout");
        invalidTimeout["timeoutMs"] = 99;
        AssertError(await fixture.Call(invalidTimeout), HttpStatusCode.BadRequest, "INVALID_REQUEST");
        Check(fixture.Ledger.Dequeue() == null && fixture.Ledger.Find("invalid-generation") == null && fixture.Ledger.Find("invalid-timeout") == null, "Invalid request reached the execution ledger.");
    }

    private static async Task ConflictingId()
    {
        using var fixture = new Fixture();
        var originalCall = fixture.Call(Body("conflict-http", new JObject { ["cell"] = 1 }));
        var original = await fixture.WaitForQueuedRequest();
        AssertError(await fixture.Call(Body("conflict-http", new JObject { ["cell"] = 2 })), HttpStatusCode.BadRequest, "REQUEST_ID_CONFLICT");
        Check(ReferenceEquals(fixture.Ledger.Find("conflict-http"), original) && fixture.Ledger.Dequeue() == null, "Conflict replaced or requeued the original action.");
        Check(original.TryStart(), "Original conflicting-ID action could not start.");
        var result = Success(original.Id);
        fixture.Ledger.Complete(original, result);
        Check(JToken.DeepEquals((await originalCall).Body, result), "Conflict damaged original caller completion.");
    }

    private static async Task OversizedBody()
    {
        using var fixture = new Fixture();
        var response = await fixture.SendDeclaredLength(1024 * 1024 + 1);
        AssertError(response, HttpStatusCode.BadRequest, "REQUEST_TOO_LARGE");
        Check(fixture.Ledger.Dequeue() == null, "Oversized HTTP body queued an action.");
    }

    private static async Task OversizedChunkedBody()
    {
        using var fixture = new Fixture();
        var response = await fixture.Send(new string('x', 1024 * 1024 + 1), chunked: true);
        AssertError(response, HttpStatusCode.BadRequest, "REQUEST_TOO_LARGE");
        Check(fixture.Ledger.Dequeue() == null, "Oversized chunked HTTP body queued an action.");
    }

    private static void CredentialFile()
    {
        using var fixture = new Fixture();
        var data = JObject.Parse(File.ReadAllText(fixture.RuntimePath));
        Check(data.Value<string>("url").StartsWith("http://127.0.0.1:", StringComparison.Ordinal), "Runtime address is not loopback.");
        Check(Convert.FromBase64String(data.Value<string>("token")).Length == 32, "Runtime credential has unexpected entropy length.");
        Check(data.Value<string>("sessionId") == BridgeRuntime.SessionId, "Runtime file session does not match this bridge.");
        if (!OperatingSystem.IsWindows())
            Check(File.GetUnixFileMode(fixture.RuntimePath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "Runtime credential file is not mode 0600.");
        Check(Directory.GetFiles(fixture.DirectoryPath, "*.tmp").Length == 0, "Credential publication left a temporary file.");
    }

    private static void DisposeOwnership()
    {
        using (var own = new Fixture())
        {
            own.Server.Dispose();
            Check(!File.Exists(own.RuntimePath), "Disposing bridge did not remove its own runtime file.");
            own.Server.Dispose();
        }
        using (var foreign = new Fixture())
        {
            var replacement = JObject.Parse(File.ReadAllText(foreign.RuntimePath));
            replacement["sessionId"] = "another-session";
            File.WriteAllText(foreign.RuntimePath, replacement.ToString(Formatting.None));
            foreign.Server.Dispose();
            Check(File.Exists(foreign.RuntimePath) && JToken.DeepEquals(JObject.Parse(File.ReadAllText(foreign.RuntimePath)), replacement), "Disposing bridge removed another session's runtime file.");
        }
    }

    private static void DisposeSameSessionReplacement()
    {
        using var fixture = new Fixture();
        var replacement = JObject.Parse(File.ReadAllText(fixture.RuntimePath));
        replacement["token"] = "replacement-bridge-token";
        File.WriteAllText(fixture.RuntimePath, replacement.ToString(Formatting.None));
        fixture.Server.Dispose();
        Check(File.Exists(fixture.RuntimePath) && JToken.DeepEquals(JObject.Parse(File.ReadAllText(fixture.RuntimePath)), replacement), "Disposing an older bridge removed replacement credentials from the same process session.");
    }

    private static JObject Body(string id, JObject args = null) => new JObject {
        ["id"] = id, ["method"] = "game.action", ["args"] = args ?? new JObject(), ["timeoutMs"] = 5000
    };

    private static JObject Success(string id, JObject data = null) => new JObject {
        ["id"] = id, ["ok"] = true, ["sessionId"] = BridgeRuntime.SessionId,
        ["worldGeneration"] = BridgeRuntime.WorldGeneration, ["data"] = data ?? new JObject()
    };

    private static void AssertError(Response response, HttpStatusCode status, string code)
    {
        Check(response.Status == status, $"Expected HTTP {(int)status}, received {(int)response.Status}: {response.Body}");
        Check(response.Body.Value<bool>("ok") == false && response.Body["error"]?.Value<string>("code") == code, "Unexpected bridge error: " + response.Body);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record Response(HttpStatusCode Status, JObject Body, string CacheControl);

    private sealed class Fixture : IDisposable
    {
        public readonly RequestLedger Ledger = new RequestLedger();
        public readonly string DirectoryPath = Path.Combine(Path.GetTempPath(), "oni-mcp-http-test-" + Guid.NewGuid().ToString("N"));
        public string RuntimePath => Path.Combine(DirectoryPath, "runtime.json");
        public BridgeServer Server { get; private set; }
        private readonly HttpClient client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
        private readonly string url;
        private readonly string token;

        public Fixture()
        {
            BridgeRuntime.SessionId = Guid.NewGuid().ToString("N");
            BridgeRuntime.WorldGeneration = 1;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                // Ask the OS for an unused port; retry the narrow release/bind race if another process wins.
                var reservation = new TcpListener(IPAddress.Loopback, 0);
                reservation.Start();
                int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
                reservation.Stop();
                Server = new BridgeServer(Ledger, port);
                try { Server.Start(RuntimePath); break; }
                catch (HttpListenerException) when (attempt < 2) { Server.Dispose(); }
            }
            var runtime = JObject.Parse(File.ReadAllText(RuntimePath));
            url = runtime.Value<string>("url");
            token = runtime.Value<string>("token");
        }

        public Task<Response> Call(JObject body, bool authenticate = true, string authorization = null, string origin = null) =>
            Send(body.ToString(Formatting.None), authenticate, authorization, origin);

        public async Task<Response> Send(string body, bool authenticate = true, string authorization = null, string origin = null, string path = "/call", HttpMethod method = null, bool chunked = false)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Post, url + path) {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            if (authenticate) request.Headers.TryAddWithoutValidation("Authorization", authorization ?? "Bearer " + token);
            if (origin != null) request.Headers.TryAddWithoutValidation("Origin", origin);
            if (chunked) request.Headers.TransferEncodingChunked = true;
            using var response = await client.SendAsync(request);
            return new Response(response.StatusCode, JObject.Parse(await response.Content.ReadAsStringAsync()), response.Headers.CacheControl?.ToString());
        }

        public async Task<Response> SendDeclaredLength(int length)
        {
            // Header rejection closes the socket before an oversized upload can finish. Send just
            // the headers here; the separate chunked test verifies the actual streamed byte limit.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var connection = new TcpClient();
            var address = new Uri(url);
            await connection.ConnectAsync(IPAddress.Loopback, address.Port, timeout.Token);
            using var stream = connection.GetStream();
            var headers = "POST /call HTTP/1.1\r\nHost: " + address.Authority + "\r\nAuthorization: Bearer " + token +
                "\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: " + length + "\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), timeout.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string raw = await reader.ReadToEndAsync(timeout.Token);
            int separator = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            Check(separator >= 0, "Bridge did not produce an HTTP error response for oversized declared length.");
            int status = int.Parse(raw.Split(' ')[1]);
            return new Response((HttpStatusCode)status, JObject.Parse(raw.Substring(separator + 4)), null);
        }

        public async Task<PendingRequest> WaitForQueuedRequest()
        {
            var deadline = Stopwatch.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                var request = Ledger.Dequeue();
                if (request != null) return request;
                await Task.Delay(5);
            }
            throw new TimeoutException("Authenticated HTTP request was not admitted within three seconds.");
        }

        public void Dispose()
        {
            Server?.Dispose();
            client.Dispose();
            if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
