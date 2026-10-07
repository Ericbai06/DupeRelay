using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SharedReloadPublicationFailureTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS shared reload publication failure containment"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        string root = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer");
        string Method(string relative, string name) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, relative)))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToFullString();
        string begin = Method("Integration/Bootstrap/MultiplayerPersistentRoot.SharedReload.cs", "TryBeginSharedHostReload");
        string take = Method("Integration/Transport/ProductionSessionFactory.cs", "TryTakeJoinPointForAdmission");
        const string fixture = """
            using System;
            using ONI_Together.Diagnostics;
            using ONI_Together.Multiplayer.Integration.Runtime;
            namespace ONI_Together.Diagnostics { public static class ProductionLog { public static void Log(string s){} public static void LogError(string s){} } }
            namespace Presentation { public class RecoveryViewPosition { public static RecoveryViewPosition Capture()=>new(); } }
            namespace GameBridge.Native.Harmony { public static class NativeHarmonyBootstrap {
                public static Exception StoppedBecause;
                public static void StopLoadedWorldAfterTerminalFailure(Exception failure){StoppedBecause=failure;}
            } }
            public sealed class HostAuthorityTerminalException:InvalidOperationException {public HostAuthorityTerminalException():base("QueueRejected after publication"){} }
            public sealed class SealedCanonicalArtifact {public object Snapshot=new();public object SnapshotGeneration=new();}
            public sealed class HostRoomReloadPoint {public object Receipt=new();public object LivePeers=new();}
            public sealed class HostAuthorityCoordinator {
                public Exception Failure;public bool Terminal;
                public bool TryScheduleSharedJoinPoint(object snapshot,object generation,object peers,out string refusal){
                    refusal=null;if(Failure!=null){Terminal=true;throw Failure;}return true;
                }
            }
            public class Activation {public int Terminations;public virtual bool TryTerminate(){Terminations++;return true;} }
            public sealed class ProductionSessionActivationOwner:Activation {
                public bool Accept=true,Automatic,Throw;public int Requests;public Exception Requested;
                public bool RequestRecovery(Exception failure){Requests++;Requested=failure;if(Throw)throw new Exception("dispatch failed");
                    if(!Accept)return false;SessionRecovery.Request("host:QueueRejected",Automatic);return true;}
            }
            public sealed class DispatchGate {public bool Closed;public void FailClosed(){Closed=true;} }
            public sealed class Channel {
                public bool Refuse,Active;
                public bool TryBeginHost(object artifact,object receipt,object peers,Func<bool> armCut){
                    if(Refuse)return false;if(!armCut())return false;Active=true;return true;
                }
            }
            public interface IHostCanonicalJoinPointSource {bool TryTakeHostJoinPoint();}
            public sealed class ThrowingJoinPoint:IHostCanonicalJoinPointSource {
                public Exception Failure;public bool TryTakeHostJoinPoint(){throw Failure;}
            }
            public partial class Probe {
                Channel _roomReload=new();bool _sharedHostLoadFailed;Presentation.RecoveryViewPosition _sharedHostView;
                public DispatchGate WorldLoadDispatchGate=new();public Activation SessionActivation;
                static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
                public static void Run(){
                    SessionRecovery.Clear();GameBridge.Native.Harmony.NativeHarmonyBootstrap.StoppedBecause=null;
                    var owner=new ProductionSessionActivationOwner();var root=new Probe{SessionActivation=owner};
                    root._roomReload.Refuse=true;
                    Check(!root.TryBeginSharedHostReload(new(),new(),new())&&!root.WorldLoadDispatchGate.Closed
                        &&owner.Requests==0&&SessionRecovery.Read().Phase==SessionRecoveryPhase.None,
                        "ordinary preflight refusal became a world failure");
                    foreach(bool automatic in new[]{false,true}) {
                        SessionRecovery.Clear();var fault=new HostAuthorityTerminalException();var authority=new HostAuthorityCoordinator{Failure=fault};
                        owner=new ProductionSessionActivationOwner{Automatic=automatic};root=new Probe{SessionActivation=owner};
                        Check(!root.TryBeginSharedHostReload(authority,new(),new())&&authority.Terminal&&!root._roomReload.Active,
                            "fixture did not reproduce post-publication failure before channel activation");
                        Check(root.WorldLoadDispatchGate.Closed&&root._sharedHostLoadFailed&&owner.Requests==1
                            &&ReferenceEquals(owner.Requested,fault)&&ReferenceEquals(GameBridge.Native.Harmony.NativeHarmonyBootstrap.StoppedBecause,fault),
                            "authority fault was swallowed or its original cause was replaced");
                        Check(SessionRecovery.Read().Phase==(automatic?SessionRecoveryPhase.Scheduled:SessionRecoveryPhase.Paused),
                            "failed cut was left without explicit recovery or pause");
                    }
                    foreach(int unavailable in new[]{0,1,2}) {
                        SessionRecovery.Clear();owner=new ProductionSessionActivationOwner{Accept=false,Throw=unavailable==1};
                        root=new Probe{SessionActivation=unavailable==2?null:owner};
                        Check(!root.TryBeginSharedHostReload(new HostAuthorityCoordinator{Failure=new HostAuthorityTerminalException()},new(),new())
                            &&root.WorldLoadDispatchGate.Closed&&SessionRecovery.Read().Phase==SessionRecoveryPhase.Paused,
                            "unavailable/refused/throwing recovery owner did not leave a visible safe pause");
                        if(unavailable!=2){SessionRecovery.ExitFromPresentation();Check(owner.Terminations==1,"fallback pause omitted explicit exit action");}
                    }
                    SessionRecovery.Clear();var original=new HostAuthorityTerminalException();
                    var slot=new SlotProbe{_joinPoints=new ThrowingJoinPoint{Failure=original}};
                    try{slot.TryTakeJoinPointForAdmission();throw new Exception("terminal authority failure became false");}
                    catch(HostAuthorityTerminalException error){Check(ReferenceEquals(error,original),"terminal authority cause changed crossing admission slot");}
                    slot._joinPoints=new ThrowingJoinPoint{Failure=new ArgumentException("ordinary preflight")};
                    Check(!slot.TryTakeJoinPointForAdmission(),"ordinary preflight handling changed");
                }
            """;
        string ending = "}\npublic class SlotProbe { readonly object _gate=new(); public IHostCanonicalJoinPointSource _joinPoints; " + take + "}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("SharedPublication_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(fixture + begin + ending),
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Integration/Runtime/SessionRecovery.cs"))) },
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();var emitted = compilation.Emit(output);
        if (!emitted.Success) throw new InvalidOperationException("Shared publication fixture failed: " + string.Join("; ", emitted.Diagnostics));
        Assembly.Load(output.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);
    }
}
