using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class NetworkLoggingRegressionTests
{
    private const string LanPath = "Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs";
    private const string SteamPath = "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.Carriers.cs";

    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS network lazy warnings and Release transfer progress");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL network logging regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyWarningCallSites();
        foreach (bool debug in new[] { false, true }) VerifyTransferProgress(debug);
    }

    private static void VerifyWarningCallSites()
    {
        int parameterized = 0;
        foreach (string path in new[] { LanPath, SteamPath })
        {
            foreach (InvocationExpressionSyntax call in Parse(Source(path)).DescendantNodes()
                         .OfType<InvocationExpressionSyntax>().Where(call =>
                             call.Expression.ToString() == "ProductionLog.WarnEverySeconds"))
            {
                SeparatedSyntaxList<ArgumentSyntax> args = call.ArgumentList.Arguments;
                Require(IsStableKey(args[0].Expression), "warning key grows with peer/session/result: " + call);
                Require(args.Last().Expression is LambdaExpressionSyntax lambda
                    && lambda.Modifiers.Any(token => token.IsKind(SyntaxKind.StaticKeyword)),
                    "suppressed warnings must not construct captured delegates: " + call);
                if (args.Count != 4) continue;
                parameterized++;
                Require(!args[2].Expression.DescendantNodesAndSelf().Any(node =>
                    node is InvocationExpressionSyntax or InterpolatedStringExpressionSyntax
                    || node.IsKind(SyntaxKind.AddExpression)),
                    "warning state eagerly formats an exception or message before admission: " + call);
            }
        }
        Require(parameterized >= 6, "network exception/progress warnings lost their lazy state argument");
    }

    private static bool IsStableKey(ExpressionSyntax expression)
        => expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            || expression is ConditionalExpressionSyntax conditional
                && IsStableKey(conditional.WhenTrue) && IsStableKey(conditional.WhenFalse);

    private static void VerifyTransferProgress(bool debug)
    {
        MethodDeclarationSyntax dispatch = Parse(Source(SteamPath)).DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == "TryDispatchWireMessage");
        var options = new CSharpParseOptions(preprocessorSymbols: debug ? new[] { "DEBUG" } : Array.Empty<string>());
        var trees = new[]
        {
            CSharpSyntaxTree.ParseText(Source("Diagnostics/ProductionLog.cs"), options),
            CSharpSyntaxTree.ParseText(Source("Diagnostics/LogRateLimiter.cs"), options),
            CSharpSyntaxTree.ParseText(Source("Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.Transfer.cs"), options),
            CSharpSyntaxTree.ParseText(Fixture.Replace("/* actual dispatch */", dispatch.ToFullString(), StringComparison.Ordinal), options)
        };
        // The full headless executable's TPA also includes ONI_Together and
        // game/plugin dependencies. Referencing those would bind the extracted
        // method to their real transport types instead of this isolated seam.
        // Only framework assemblies beside CoreLib belong in this compilation.
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => string.Equals(Path.GetDirectoryName(path), runtimeDirectory, StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("NetworkLogging_" + Guid.NewGuid(), trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        Require(emitted.Success, "network logging fixture failed to compile: " + string.Join("; ", emitted.Diagnostics));
        Require(!emitted.Diagnostics.Any(diagnostic => diagnostic.Id == "CS0436"),
            "network logging fixture imported a product type instead of its isolated stub");
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.Integration.Transport.Native.Steam.Probe")!
            .GetMethod("Run")!.Invoke(null, new object[] { debug });
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Source(string relative)
    {
        string root = Directory.GetCurrentDirectory();
        while (!Directory.Exists(Path.Combine(root, "ONI_Together")))
            root = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("repository root not found");
        return File.ReadAllText(Path.Combine(root, "ONI_Together", relative));
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using ONI_Together.Diagnostics;
        namespace PeterHan.PLib.Core {
            public static class PUtil {
                public static readonly List<string> Info = new List<string>();
                public static readonly List<string> Warnings = new List<string>();
                public static void LogDebug(string message) { Info.Add(message); }
                public static void LogWarning(string message) { Warnings.Add(message); }
            }
        }
        public class WirePayload { public const int MaximumPayloadBytes = 16 * 1024 * 1024; }
        public struct HSteamNetConnection { }
        public enum CanonicalWireIngressResult { Rejected, Applied }
        public class TrustedTransportIdentity { public bool SenderIsHost = true; }
        public static class SessionLoadingProgress {
            public static int Updates, Clears;
            public static long LastBytes;
            public static void ReceiveBytes(ulong id, long received, long total) {
                if (id == 0 || received <= 0 || received >= total) throw new Exception("invalid partial transfer progress");
                Updates++; LastBytes = received;
            }
            public static void ForgetTransfer() { Clears++; LastBytes = 0; }
        }
        namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam {
            public class Probe {
                class Ingress {
                    public int Count; public byte[] Bytes;
                    public CanonicalWireIngressResult Dispatch(byte[] bytes, TrustedTransportIdentity source) {
                        Count++; Bytes = bytes; return CanonicalWireIngressResult.Applied;
                    }
                }
                readonly Ingress _ingress = new Ingress();
                readonly SteamWireReassembler _assembler = new SteamWireReassembler();
                SteamWireReassembler WireReassembler(HSteamNetConnection connection) { return _assembler; }
                void ResetWireReassembler(HSteamNetConnection connection) { _assembler.Reset(); }
                /* actual dispatch */
                static void Check(bool condition, string detail) { if (!condition) throw new Exception(detail); }
                public static void Run(bool debug) {
                    ProductionLog.ForgetRoleAndTick();
                    var probe = new Probe();
                    var connection = new HSteamNetConnection();
                    var source = new TrustedTransportIdentity();
                    byte[] bytes = Enumerable.Range(0, 1200000).Select(index => (byte)index).ToArray();
                    var fragments = SteamWireTransfer.Fragment(bytes, 23);
                    Check(fragments.Count > 16, "fixture must exercise intermediate fragment diagnostics");
                    for (int index = 0; index < fragments.Count; index++) {
                        bool complete = probe.TryDispatchWireMessage(connection, fragments[index], source, out var status);
                        Check(complete == (index == fragments.Count - 1), "fragment completion semantics changed");
                        Check(status == (complete ? CanonicalWireIngressResult.Applied : CanonicalWireIngressResult.Rejected),
                            "fragment ingress result changed");
                    }
                    Check(probe._ingress.Count == 1 && bytes.SequenceEqual(probe._ingress.Bytes),
                        "logging changes altered payload delivery or bytes");
                    Check(SessionLoadingProgress.Updates == fragments.Count - 1 && SessionLoadingProgress.Clears == 1,
                        "Release omitted measured per-fragment progress or final cleanup");
                    var info = PeterHan.PLib.Core.PUtil.Info;
                    Check(info.Count == 2 + (debug ? (fragments.Count - 1) / 8 : 0),
                        "Release retained intermediate diagnostics or lost a transfer boundary");
                    Check(info[0].Contains("receiving transfer") && info[info.Count - 1].Contains("transfer completed"),
                        "transfer start/completion events disappeared");
                    for (int index = 0; index < 3; index++)
                        Check(!probe.TryDispatchWireMessage(connection, fragments[1], source, out _),
                            "orphan fragment was accepted");
                    probe.TryDispatchWireMessage(connection, fragments[0], source, out _);
                    Check(!probe.TryDispatchWireMessage(connection, fragments[3], source, out _),
                        "out-of-order fragment was accepted");
                    var warnings = PeterHan.PLib.Core.PUtil.Warnings;
                    Check(warnings.Count == 2 && warnings.All(message => message.Contains("occurrences=1")),
                        "repeated fragment failures flooded logs or lost their first counted warning");
                    Check(warnings.Any(message => message.Contains("was abandoned")), "transfer failure event disappeared");
                    Check(probe._ingress.Count == 1 && SessionLoadingProgress.LastBytes == 0
                        && SessionLoadingProgress.Clears == 5, "failed transfer leaked bytes or loading progress");
                }
            }
        }
        """;
}
