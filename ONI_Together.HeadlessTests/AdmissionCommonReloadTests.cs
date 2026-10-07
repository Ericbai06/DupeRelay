using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class AdmissionCommonReloadTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS admission common reload gate"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        string source = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Transport/SessionControlIngress.cs"));
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var publish = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PublishAdmission");
        var hello = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "HandleHello");
        if (hello.ToString().Contains("TryTakeJoinPointForAdmission", StringComparison.Ordinal))
            throw new InvalidOperationException("Hello still schedules a common reload after publication.");
        var refusal = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Common/Session/SessionControlContracts.cs")))
            .GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "ClientAdmissionRefusal");
        var latch = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs")))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "TryLatchHostRefusal");
        var faultCause = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs")))
            .GetRoot().DescendantNodes().OfType<EnumDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "TransportFaultCause");
        const string fixture = """
            using System;
            using System.Globalization;
            using System.Collections.Generic;
            enum SessionControlIngressStatus { Rejected, Terminal, Applied }
            enum SessionAdmissionDisposition { Accepted, Rejected, Terminal }
            public enum SessionControlDiscriminant { Refusal }
            public interface ISessionControlMessage { }
            static class SessionControlValues { public static string RequireIdentity(string value, string name) => value; }
            class AuthenticatedControlBootstrap { public Handshake ClientHandshake = new Handshake(); }
            class Handshake { public string RefusalReason; }
            class TransportPumpOutcome {
                public TransportFaultCause FaultCause; public Exception Inner;
                public static TransportPumpOutcome Faulted(TransportFaultCause cause, Exception error)
                    => new TransportPumpOutcome { FaultCause = cause, Inner = error };
            }
            class LogicalPeerId { public string Value = "42"; }
            class ClientAdmission { public LogicalPeerId Peer = new LogicalPeerId(); public object LeaseBinding = "binding"; }
            class HostAdmissionResult {
                public SessionAdmissionDisposition Disposition = SessionAdmissionDisposition.Accepted;
                public ClientAdmission Admission = new ClientAdmission(); public string Detail = "rejected reason";
            }
            class Source { public ulong AuthenticatedSenderId = 42; }
            class TrustedTransportBinding { public Source Source = new Source(); public object Connection = "binding"; }
            static class LeaseBinding { public static object FromTrustedConnection(object value) => value; }
            class ImmutablePayload { }
            static class ProductionLog { public static void LogWarning(string value) { } public static void LogError(string value) { } }
            public class AdmissionCommonReloadProbe {
                readonly List<string> events = new List<string>();
                Admissions _hostAdmissions; Codec _admissionCodec; Transport _hostTransport;
                Promotions _promotions; Transfer _hostSnapshotTransfer;
                class Admissions {
                    public bool Allowed; public List<string> Events;
                    public bool TryTakeJoinPointForAdmission() { Events.Add("joinpoint"); return Allowed; }
                    public void RetirePeer(LogicalPeerId peer) { Events.Add("retire:" + peer.Value); }
                    public bool TryPrepareReady(ClientAdmission admission) { Events.Add("ready"); return true; }
                }
                class Codec {
                    public List<string> Events;
                    public ImmutablePayload Encode(ClientAdmission admission) { Events.Add("encode"); return new ImmutablePayload(); }
                }
                class Transport {
                    public List<string> Events;
                    public bool TrySendAdmission(TrustedTransportBinding peer, ImmutablePayload bytes) { Events.Add("admission"); return true; }
                }
                class Promotions {
                    public List<string> Events;
                    public bool TryPromoteAcceptedHostPeer(TrustedTransportBinding peer, ClientAdmission admission) { Events.Add("promote"); return true; }
                }
                class Transfer {
                    public List<string> Events;
                    public bool TrySendSnapshot(TrustedTransportBinding peer, ClientAdmission admission) { Events.Add("snapshot"); return true; }
                }
                static string Describe(Source source) => source.AuthenticatedSenderId.ToString();
                void SendRefusal(TrustedTransportBinding peer, string reason) { events.Add("refusal"); Reason = reason; }
                TransportPumpOutcome LastFault;
                void LatchClientHandshakeFault(TransportPumpOutcome fault) { LastFault = fault; }
                string Reason;
                public static void Run() {
                    var probe = new AdmissionCommonReloadProbe();
                    probe._hostAdmissions = new Admissions { Events = probe.events };
                    probe._admissionCodec = new Codec { Events = probe.events };
                    probe._hostTransport = new Transport { Events = probe.events };
                    probe._promotions = new Promotions { Events = probe.events };
                    probe._hostSnapshotTransfer = new Transfer { Events = probe.events };
                    var result = new HostAdmissionResult(); var peer = new TrustedTransportBinding();
                    Check(probe.PublishAdmission(result, peer) == SessionControlIngressStatus.Rejected,
                        "busy common reload was not a recoverable admission refusal");
                    Check(string.Join(",", probe.events) == "joinpoint,retire:42,refusal",
                        "busy common reload sent material or retained its loading lease");
                    Check(probe.Reason.Contains("common snapshot reload") && probe.Reason.Contains("retry"),
                        "joiner did not receive an actionable common reload reason");
                    probe.events.Clear(); probe._hostAdmissions.Allowed = true;
                    Check(probe.PublishAdmission(result, peer) == SessionControlIngressStatus.Applied,
                        "healthy common reload no longer admits the joiner");
                    Check(string.Join(",", probe.events) == "joinpoint,encode,admission,promote,snapshot,ready",
                        "admission or snapshot escaped before the common reload was armed");
                    probe.events.Clear(); result.Disposition = SessionAdmissionDisposition.Rejected;
                    Check(probe.PublishAdmission(result, peer) == SessionControlIngressStatus.Rejected
                        && string.Join(",", probe.events) == "refusal", "rejected hello started a reload");
                    probe.events.Clear(); result.Disposition = SessionAdmissionDisposition.Accepted;
                    result.Admission.LeaseBinding = "wrong";
                    Check(probe.PublishAdmission(result, peer) == SessionControlIngressStatus.Terminal
                        && probe.events.Count == 0, "invalid binding started a reload");
                    var bootstrap = new AuthenticatedControlBootstrap();
                    Check(!ClientAdmissionRefusal.IsTransientReason(null)
                        && !probe.TryLatchHostRefusal(bootstrap), "missing refusal was treated as transient");
                    foreach (string reason in new[] { ClientAdmissionRefusal.CommonReloadBusyReason,
                        ClientAdmissionRefusal.SnapshotRecutBusyReason }) {
                        bootstrap.ClientHandshake.RefusalReason = reason;
                        Check(ClientAdmissionRefusal.IsTransientReason(reason)
                            && probe.TryLatchHostRefusal(bootstrap)
                            && probe.LastFault.FaultCause == TransportFaultCause.HostTemporarilyUnavailable
                            && (int)probe.LastFault.FaultCause == 9
                            && probe.LastFault.Inner.Message == reason,
                            "known authenticated busy refusal was not classified for bounded retry");
                    }
                    foreach (string reason in new[] { "wrong password", "unsupported version", "snapshot corrupt",
                        "the host could not re-cut its world for this join.", "busy, please retry", "",
                        ClientAdmissionRefusal.CommonReloadBusyReason + " ",
                        "diagnostic: " + ClientAdmissionRefusal.SnapshotRecutBusyReason }) {
                        bootstrap.ClientHandshake.RefusalReason = reason;
                        Check(!ClientAdmissionRefusal.IsTransientReason(reason)
                            && probe.TryLatchHostRefusal(bootstrap)
                            && probe.LastFault.FaultCause == TransportFaultCause.HostRefusedAdmission,
                            "arbitrary, version or credential refusal became retryable");
                    }
                }
                static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("AdmissionCommonReload_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(fixture + publish + latch + "}"),
                CSharpSyntaxTree.ParseText("using System;\n" + refusal + "\n" + faultCause) },
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var emitted = compilation.Emit(output);
        if (!emitted.Success)
            throw new InvalidOperationException("Admission common reload fixture did not compile: "
                + string.Join("; ", emitted.Diagnostics));
        Assembly.Load(output.ToArray()).GetType("AdmissionCommonReloadProbe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
