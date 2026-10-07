namespace ONI_Together.HeadlessTests;

internal static partial class HostTickPacingRegressionTests
{
    // Run the actual root scheduling method and forwarding method. A rejected
    // cut must retain timing remainder; an accepted cut clears it before the
    // synchronous load can return, even if no native Begin observes Loading.
    private const string ReloadFixture = """
        using System;
        public sealed class HostRoomReloadPoint {public System.Collections.Generic.List<int> LivePeers=new();}
        public sealed class HostAuthorityCoordinator {
            public bool Allowed=true;public int Calls;
            public HostRoomReloadPoint ReadRoomReloadPoint()=>null;
            public bool TryScheduleJoinPoint(object snapshot,long generation,out string refusal) {
                Calls++;refusal=Allowed?"":"refused";return Allowed;
            }
        }
        public interface IHostJoinPointReloadOwner {string BeginHostJoinPointReload(SealedCanonicalArtifact artifact);}
        public sealed class ReloadOwner:IHostJoinPointReloadOwner {
            public Action OnBegin;public string Failure="";public int Calls;
            public string BeginHostJoinPointReload(SealedCanonicalArtifact artifact){Calls++;OnBegin?.Invoke();return Failure;}
        }
        public sealed class SealedCanonicalArtifact {
            public object Snapshot=new object();public long SnapshotGeneration=1;public bool Current=true;
            public bool IsCurrent()=>Current;
        }
        public sealed class TestArtifacts {
            public SealedCanonicalArtifact Artifact=new SealedCanonicalArtifact();
            public bool TryReadPublished(out SealedCanonicalArtifact artifact){artifact=Artifact;return artifact!=null;}
        }
        public sealed class TestHostPlane {
            public HostAuthorityCoordinator Coordinator;
            public HostAuthorityCoordinator ReadCoordinator()=>Coordinator;
        }
        public sealed class TestPlanes {public TestHostPlane Host=new TestHostPlane();}
        public sealed class TestActivation {public int Terminations;public void TryTerminate(){Terminations++;}}
        public static class ProductionLog {public static void Log(string message){}public static void LogError(string message){}}
        public sealed class PersistentPacingProbe {
            private readonly object _gate=new object();private readonly HostSimulationLoop _hostLifecycle;
            public PersistentPacingProbe(HostSimulationLoop host){_hostLifecycle=host;}
            /* FORWARD_SUSPEND */
        }
        public sealed class ReloadRootProbe {
            private readonly object _sessionGate=new object();
            private readonly TestPlanes _planes=new TestPlanes();
            private readonly IHostJoinPointReloadOwner _joinPointReloadOwner;
            private readonly TestArtifacts _sessionArtifacts;
            private readonly PersistentPacingProbe _simulationLoop;
            public TestActivation SessionActivation=new TestActivation();
            private bool TryBeginSharedHostReload(HostAuthorityCoordinator coordinator,SealedCanonicalArtifact artifact,HostRoomReloadPoint point)
                => throw new Exception("This pacing fixture exercises admission with no existing live peers.");
            public ReloadRootProbe(HostSimulationLoop host,HostAuthorityCoordinator coordinator,ReloadOwner owner,TestArtifacts artifacts) {
                _planes.Host.Coordinator=coordinator;_joinPointReloadOwner=owner;_sessionArtifacts=artifacts;
                _simulationLoop=new PersistentPacingProbe(host);
            }
            /* ROOT_JOIN_POINT */
        }
        public static class PacingReloadProbe {
            private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
            private static readonly NativeSimulationInvocation Armed=new NativeSimulationInvocation.ArmedCanonicalPlan(new CanonicalNativeStepPlan(0.1f));
            private static bool Tick(HostSimulationLoop host,double now) {
                host.Clock.Now=now;var execution=host.Begin(Armed) as SimulationTickStart.Execute;
                if(execution==null)return false;host.Complete(execution.Lease);return true;
            }
            private static HostSimulationLoop StartedHost() {
                var host=new HostSimulationLoop(new Authority(),new HoldGate());
                Check(Tick(host,0),"initial routed test tick was not issued");return host;
            }
            private static void CheckColdResume(HostSimulationLoop host) {
                Check(Tick(host,5000),"scheduled reload did not resume immediately");
                Check(!Tick(host,5016),"scheduled reload carried old pacing debt into resumed frames");
                Check(Tick(host,5100.1),"scheduled reload did not resume the full plan interval");
            }
            public static void Run() {
                foreach(int refusal in new[]{0,1,2,3,4}) {
                    var host=StartedHost();var coordinator=new HostAuthorityCoordinator();var owner=new ReloadOwner();var artifacts=new TestArtifacts();
                    if(refusal==0)coordinator.Allowed=false;
                    if(refusal==1)coordinator=null;
                    if(refusal==2)owner=null;
                    if(refusal==3)artifacts.Artifact=null;
                    if(refusal==4)artifacts.Artifact.Current=false;
                    var root=new ReloadRootProbe(host,coordinator,owner,artifacts);
                    Check(!root.TryTakeHostJoinPoint(),"refused or unavailable reload was reported as scheduled");
                    Check(Tick(host,150) && Tick(host,200.1),"refused reload discarded valid pacing remainder");
                    Check(owner==null || owner.Calls==0,"refused cut entered native reload");
                    Check(root.SessionActivation.Terminations==0,"ordinary cut refusal terminated the session");
                }
                {
                    var host=StartedHost();var owner=new ReloadOwner();
                    var root=new ReloadRootProbe(host,new HostAuthorityCoordinator(),owner,new TestArtifacts());
                    // Synchronous load can complete without one intervening Begin.
                    Check(root.TryTakeHostJoinPoint() && owner.Calls==1,"accepted reload was not started");
                    CheckColdResume(host);
                }
                {
                    var host=StartedHost();var owner=new ReloadOwner{OnBegin=()=>CheckColdResume(host)};
                    var root=new ReloadRootProbe(host,new HostAuthorityCoordinator(),owner,new TestArtifacts());
                    // The owner sees the cold schedule on entry, so forwarding
                    // after BeginHostJoinPointReload would fail this scenario.
                    Check(root.TryTakeHostJoinPoint(),"reload owner did not observe suspension before entry");
                }
                {
                    var host=StartedHost();var owner=new ReloadOwner{Failure="load refused"};
                    var root=new ReloadRootProbe(host,new HostAuthorityCoordinator(),owner,new TestArtifacts());
                    Check(!root.TryTakeHostJoinPoint() && owner.Calls==1 && root.SessionActivation.Terminations==1,
                        "accepted cut followed by load failure lost its terminal behavior");
                }
            }
        }
        """;
}
