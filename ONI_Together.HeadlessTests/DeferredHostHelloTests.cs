using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class DeferredHostHelloTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS deferred host hello deadlines and binding isolation"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer/Integration/Transport");
        var hello = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, "SessionControlIngress.cs")))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "HandleHello");
        const string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Diagnostics;
            using ONI_Together.Multiplayer.Common.Session;
            namespace ONI_Together.Multiplayer.Common.Session {
                public sealed class ClientHello { public string Tag; public ClientHello(string tag){Tag=tag;} }
                public static class ClientAdmissionRefusal { public const string SnapshotRecutBusyReason="exact busy reason"; }
            }
            namespace ONI_Together.Multiplayer.Integration.Transport {
                public enum SessionControlIngressStatus { Applied, Rejected, Terminal }
                public interface IDeferredHostAdmissionPort { string ValidateHelloForDeferral(ClientHello hello,TrustedTransportBinding source); bool ShouldDeferHello(); void OnDeferredHellosDrained(); }
                public sealed class TrustedTransportIdentity { public ulong AuthenticatedSenderId; public long Generation; public bool SenderIsHost; }
                public sealed class TrustedTransportBinding {
                    public TrustedTransportIdentity Source; public string Connection; public string LeaseBinding;
                }
                sealed class Resolver {
                    public readonly Dictionary<ulong,TrustedTransportBinding> Current=new();
                    public bool TryResolveHostPeer(TrustedTransportIdentity source,out TrustedTransportBinding peer) {
                        if(Current.TryGetValue(source.AuthenticatedSenderId,out peer)&&peer.Source.Generation==source.Generation)return true;
                        peer=null;return false;
                    }
                }
                sealed class Admissions : IDeferredHostAdmissionPort {
                    public bool Defer=true;public bool Busy;public int Drained,Refreshed,BarrierCalls;public readonly List<string> Admitted=new();
                    public string ValidateHelloForDeferral(ClientHello hello,TrustedTransportBinding source)
                        => hello.Tag.StartsWith("invalid:",StringComparison.Ordinal)?hello.Tag.Substring(8):null;
                    public bool ShouldDeferHello(){BarrierCalls++;return Defer;}
                    public void OnDeferredHellosDrained(){Drained++;}
                    public bool TryRefreshSnapshotForAdmission(){Refreshed++;return !Busy;}
                    public string AdmitHello(ClientHello hello,TrustedTransportBinding peer){Admitted.Add(hello.Tag);return hello.Tag;}
                }
                static class ProductionLog {public static void Log(string s){}public static void LogWarning(string s){}public static void LogError(string s){} }
                public sealed partial class SessionControlIngress {
                    readonly Admissions _hostAdmissions=new();readonly Resolver _bindings=new();
                    readonly List<ulong> Refused=new();readonly List<string> RefusalReasons=new();
                    static string Describe(TrustedTransportIdentity source)=>source.AuthenticatedSenderId.ToString();
                    void SendRefusal(TrustedTransportBinding peer,string reason){
                        Refused.Add(peer.Source.AuthenticatedSenderId);RefusalReasons.Add(reason);
                    }
                    SessionControlIngressStatus PublishAdmission(string result,TrustedTransportBinding peer)=>SessionControlIngressStatus.Applied;
                    TrustedTransportBinding Add(ulong id,long generation=1) {
                        var peer=new TrustedTransportBinding{Source=new(){AuthenticatedSenderId=id,Generation=generation},Connection=id+":"+generation,LeaseBinding="lease:"+id+":"+generation};
                        _bindings.Current[id]=peer;return peer;
                    }
                    void Receive(TrustedTransportBinding peer,string tag)=>HandleHello(new ClientHello(tag),peer.Source);
                    static void Check(bool condition,string reason){if(!condition)throw new Exception(reason);}
                    public static void Run(){
                        foreach(string reason in new[]{"wrong password","unsupported protocol","wrong build","proposal fingerprint mismatch","execution fingerprint mismatch","frozen manifest mismatch"}) {
                            var invalid=new SessionControlIngress();invalid.Receive(invalid.Add(1),"invalid:"+reason);
                            Check(invalid._deferredHellos.Count==0&&invalid._hostAdmissions.BarrierCalls==0
                                &&invalid._hostAdmissions.Refreshed==0&&invalid._hostAdmissions.Admitted.Count==0
                                &&invalid.RefusalReasons.Count==1&&invalid.RefusalReasons[0]==reason,
                                "unauthorized hello held healthy world or lost its concrete refusal");
                        }
                        var p=new SessionControlIngress();var peer=p.Add(1);p.Receive(peer,"first");
                        Check(p._deferredHellos.Count==1&&p._hostAdmissions.Refreshed==0,"hello captured before sealed boundary");
                        long start=p._deferredHellos[0].StartedAt;p.Receive(peer,"changed duplicate");
                        Check(p._deferredHellos.Count==1&&p._deferredHellos[0].StartedAt==start,"duplicate extended admission deadline");
                        p.PumpDeferredHellos(start+19*Stopwatch.Frequency);
                        Check(p._hostAdmissions.Admitted.Count==0&&p.Refused.Count==0,"deferred hello ran early");
                        p.PumpDeferredHellos(start+20*Stopwatch.Frequency);
                        Check(p.Refused.Count==1&&p.RefusalReasons[0]==ClientAdmissionRefusal.SnapshotRecutBusyReason
                            &&p._deferredHellos.Count==0&&p._hostAdmissions.Drained==1,"absolute deadline did not release barrier");
                        p.PumpDeferredHellos(start+21*Stopwatch.Frequency);Check(p._hostAdmissions.Drained==1,"empty pump notified drain repeatedly");

                        p=new();peer=p.Add(1);p.Receive(peer,"first");p.Receive(peer,"changed duplicate");
                        p._hostAdmissions.Defer=false;p.Receive(peer,"duplicate at safe boundary");
                        Check(p._hostAdmissions.Admitted.Count==0,"duplicate overtook its retained request before deferred pump");
                        p.PumpDeferredHellos();
                        Check(p._hostAdmissions.Admitted.Count==1&&p._hostAdmissions.Admitted[0]=="first"
                            &&p._deferredHellos.Count==0&&p._hostAdmissions.Drained==1,"safe boundary changed request or recursively requeued");

                        p=new();peer=p.Add(1);p.Receive(peer,"departed");p._bindings.Current.Clear();p.PumpDeferredHellos();
                        Check(p._deferredHellos.Count==0&&p._hostAdmissions.Drained==1&&p.Refused.Count==0,"departed peer retained or resurrected");
                        p=new();peer=p.Add(1);p.Receive(peer,"old binding");p.Add(1,2);p._hostAdmissions.Defer=false;p.PumpDeferredHellos();
                        Check(p._hostAdmissions.Admitted.Count==0&&p._deferredHellos.Count==0,"old hello was dispatched under replacement carrier");

                        p=new();peer=p.Add(1);p.Receive(peer,"old");start=p._deferredHellos[0].StartedAt;
                        peer=p.Add(1,2);p.Receive(peer,"new");Check(p._deferredHellos[0].StartedAt==start,"carrier churn extended deadline");
                        p._hostAdmissions.Defer=false;p.PumpDeferredHellos();
                        Check(p._hostAdmissions.Admitted.Count==1&&p._hostAdmissions.Admitted[0]=="new","new binding could not replace stale pending hello");

                        p=new();for(ulong id=1;id<=33;id++)p.Receive(p.Add(id),"capacity");
                        Check(p._deferredHellos.Count==32&&p.Refused.Count==1&&p.Refused[0]==33,"pending hello capacity was not bounded");
                        p._hostAdmissions.Defer=false;p._hostAdmissions.Busy=true;p.PumpDeferredHellos();
                        Check(p._hostAdmissions.Admitted.Count==0&&p._deferredHellos.Count==0&&p._hostAdmissions.Drained==1,
                            "active group busy state requeued or admitted without a snapshot");
                    }
            """;
        string deferred = File.ReadAllText(Path.Combine(directory, "SessionControlIngress.Deferred.cs"));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("DeferredHello_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(deferred), CSharpSyntaxTree.ParseText(fixture + hello + "}}") },
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var emitted = compilation.Emit(output);
        if (!emitted.Success) throw new InvalidOperationException("Deferred hello fixture failed: " + string.Join("; ", emitted.Diagnostics));
        Assembly.Load(output.ToArray()).GetType("ONI_Together.Multiplayer.Integration.Transport.SessionControlIngress")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
