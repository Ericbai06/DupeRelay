using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientSnapshotMaterialFailureRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS client snapshot material failure regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL client snapshot material failure regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        MethodInfo run = CompileActualAdmissionCallback();
        string[] invalid = Run(run, new InvalidDataException("unsupported native layout version 5"), "Applied");
        Require(invalid.Count(item => item == "activate") == 1,
            "invalid snapshot activation was retried in its callback");
        Require(invalid.Contains("fail:client snapshot is invalid: unsupported native layout version 5"),
            "the native decoder's concrete failure did not reach session refusal");
        Require(invalid.Contains("state:Idle") && invalid.Contains("stage:Failed"),
            "an invalid snapshot remained joining/verifying after teardown");
        Require(Array.IndexOf(invalid, "drain") > Array.FindIndex(invalid, item => item.StartsWith("fail:"))
            && Array.IndexOf(invalid, "progress:Failed") > Array.IndexOf(invalid, "drain"),
            "root reset was skipped or erased the failed progress feedback");

        string[] rejected = Run(run, null, "Rejected");
        Require(rejected.Contains("fail:client activation rejected: Rejected")
            && rejected.Contains("drain") && rejected.Contains("stage:Failed"),
            "an existing activation refusal skipped its owed reset or loading failure");
        string[] awaiting = Run(run, null, "AwaitingClientMaterial");
        Require(awaiting.Contains("state:ClientJoining") && !awaiting.Contains("drain")
            && !awaiting.Any(item => item.StartsWith("fail:")),
            "pending material was turned into a failure");
        string[] applied = Run(run, null, "Applied");
        Require(applied.Contains("state:ClientLoading")
            && !applied.Any(item => item.StartsWith("fail:")),
            "valid snapshot material no longer advances to loading");

        var unknown = new NullReferenceException("unexpected programming failure");
        try
        {
            Run(run, unknown, "Applied");
            throw new InvalidOperationException("unknown exceptions were swallowed as snapshot refusals");
        }
        catch (TargetInvocationException error) when (ReferenceEquals(error.InnerException, unknown))
        {
            // Only the known decoding error is a data refusal. Unknown bugs
            // must preserve their original exception boundary.
        }
    }

    private static string[] Run(MethodInfo run, Exception? error, string result)
        => (string[])run.Invoke(null, new object?[] { error, result })!;

    private static MethodInfo CompileActualAdmissionCallback()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together",
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        MethodDeclarationSyntax callback = CSharpSyntaxTree.ParseText(File.ReadAllText(path))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "HandleClientAdmissionInstalled");
        string harness = """
            using System;
            using System.IO;
            using System.Collections.Generic;
            enum SessionState { Idle, ClientJoining, ClientLoading }
            enum SessionLoadingStage { None, Failed }
            enum RuntimeSessionActivationResult { AwaitingClientMaterial, Applied, Rejected }
            class TrustedProposalIdentity { }
            static class SessionLoadingProgress {
                public static SessionLoadingStage Stage;
                public static List<string> Events;
                public static void SetStage(SessionLoadingStage stage) {
                    Stage = stage; Events.Add("progress:" + stage);
                }
            }
            static class ProductionLog { public static void LogWarning(string message) { } }
            public class Probe {
                readonly object _gate = new object();
                SessionState _state = SessionState.ClientJoining;
                TrustedProposalIdentity _localAuthority;
                object _runtime;
                string _detail;
                bool _owed;
                readonly List<string> _events = new List<string>();
                Bridge _sessions;
                class Bridge {
                    public Exception Error;
                    public RuntimeSessionActivationResult Result;
                    public List<string> Events;
                    public object ActiveRuntime = new object();
                    public RuntimeSessionActivationResult TryActivateClient(TrustedProposalIdentity authority) {
                        Events.Add("activate");
                        if (Error != null) throw Error;
                        return Result;
                    }
                }
                void ArmClientMaterialDeadline() { _events.Add("deadline"); }
                void SetState(SessionState state, string detail) { _state = state; _detail = detail; }
                void RequireUnlocked() {
                    if (System.Threading.Monitor.IsEntered(_gate))
                        throw new Exception("teardown retained the activation-owner gate");
                }
                void FailSession(string detail) {
                    RequireUnlocked(); _events.Add("fail:" + detail);
                    _owed = true; _state = SessionState.Idle;
                    SessionLoadingProgress.Stage = SessionLoadingStage.None;
                }
                void DrainOwedRootSessionReset() {
                    RequireUnlocked(); _events.Add("drain");
                    if (_owed) { SessionLoadingProgress.Stage = SessionLoadingStage.None; _owed = false; }
                }
                public static string[] Run(Exception error, string result) {
                    var probe = new Probe();
                    probe._sessions = new Bridge { Error = error,
                        Result = (RuntimeSessionActivationResult)Enum.Parse(typeof(RuntimeSessionActivationResult), result),
                        Events = probe._events };
                    SessionLoadingProgress.Events = probe._events;
                    SessionLoadingProgress.Stage = SessionLoadingStage.None;
                    probe.HandleClientAdmissionInstalled(new TrustedProposalIdentity());
                    probe._events.Add("state:" + probe._state);
                    probe._events.Add("stage:" + SessionLoadingProgress.Stage);
                    return probe._events.ToArray();
                }
            """ + callback + "}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("MaterialFailure_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(harness) },
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var emitted = compilation.Emit(output);
        Require(emitted.Success, "real admission callback could not compile in the fault fixture: "
            + string.Join("; ", emitted.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!.GetMethod("Run")!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
