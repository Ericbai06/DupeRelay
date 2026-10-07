namespace ONI_Together.HeadlessTests;

internal static partial class HostTickPacingRegressionTests
{
    private const string Fixture = """
        using System;
        using ONI_Together.Multiplayer.Host.Simulation;
        public sealed class CanonicalNativeStepPlan {
            public float DeltaTime;public CanonicalNativeStepPlan(float delta){DeltaTime=delta;}
        }
        public abstract class NativeSimulationInvocation {
            public sealed class OrdinaryNativeCall:NativeSimulationInvocation { }
            public sealed class ArmedCanonicalPlan:NativeSimulationInvocation {
                public CanonicalNativeStepPlan Plan;public ArmedCanonicalPlan(CanonicalNativeStepPlan plan){Plan=plan;}
            }
        }
        public sealed class SimulationTickLease {
            public readonly CanonicalNativeStepPlan NativeStepPlan;
            public readonly int CanonicalGeneration;public readonly long Tick;
            public SimulationTickLease(int generation,long tick,long sequence,CanonicalNativeStepPlan plan){NativeStepPlan=plan;CanonicalGeneration=generation;Tick=tick;}
        }
        public abstract class SimulationTickStart {
            public sealed class Skip:SimulationTickStart { }
            public sealed class Execute:SimulationTickStart {
                public readonly SimulationTickLease Lease;public Execute(SimulationTickLease lease){Lease=lease;}
            }
        }
        public sealed class HostTickHandle { public int CanonicalGeneration=1;public long Tick; }
        public sealed class TickStart { public CanonicalNativeStepPlan NativeStepPlan;public long ExecutableThroughSequence; }
        public sealed class HostTickBeginOutcome { public HostTickHandle Handle;public TickStart Start; }
        public sealed class HostTickTrigger {
            public CanonicalNativeStepPlan Plan;public HostTickTrigger(CanonicalNativeStepPlan plan){Plan=plan;}
        }
        public enum HostTickAbortCode {NativePhaseFailed}
        public sealed class HostTickAbort {public HostTickAbort(HostTickAbortCode code,string detail) { }}
        public interface IHostSimulationTickAuthority {
            HostTickBeginOutcome BeginTick(HostTickTrigger trigger);
            void CompleteTick(HostTickHandle handle);void AbortTick(HostTickHandle handle,HostTickAbort reason);
        }
        public interface IHostTickHoldGate { bool ShouldHoldTicks{get;}HostPeerPacing ReadPeerPacing(); }
        public sealed class HostPeerPacing { public bool HasReports;public long SlowestFrameMicroseconds,WorstTicksBehind; }
        public sealed class Authority:IHostSimulationTickAuthority {
            public int Calls,Completed,Aborted;public bool ThrowOnAbort;
            public HostTickBeginOutcome BeginTick(HostTickTrigger trigger) {
                Calls++;return new HostTickBeginOutcome {Handle=new HostTickHandle{Tick=Calls},
                    Start=new TickStart{NativeStepPlan=trigger.Plan}};
            }
            public void CompleteTick(HostTickHandle handle){Completed++;}
            public void AbortTick(HostTickHandle handle,HostTickAbort reason){Aborted++;if(ThrowOnAbort)throw new ApplicationException("abort failure");}
        }
        public sealed class HoldGate:IHostTickHoldGate {
            public bool Hold,ThrowOnRead;public int Reads;public HostPeerPacing Pacing;
            public bool ShouldHoldTicks=>Hold;
            public HostPeerPacing ReadPeerPacing(){Reads++;if(ThrowOnRead)throw new Exception("advisory");return Pacing;}
        }
        public sealed class TestClock {
            public double Now;
            public ElapsedValue Elapsed=>new ElapsedValue{TotalMilliseconds=Now};
            public struct ElapsedValue {public double TotalMilliseconds;}
        }
        public sealed class HostSimulationLoop {
            private readonly object _gate=new object();
            private readonly IHostSimulationTickAuthority _authority;
            private readonly IHostTickHoldGate _holdGate;
            private HostTickHandle _activeHandle;
            private SimulationTickLease _activeLease,_staleLease;
            // The only substitute inside Begin's control flow is its clock.
            private readonly TestClock _pace=new TestClock();
            public TestClock Clock=>_pace;
            public void CompleteForTest()=>Complete(_activeLease);
            /* PACING_FIELD */
            /* CONSTANTS */
            /* CONSTRUCTOR */
            /* BEGIN */
            /* PEER_PACING */
            /* SESSION_LIFECYCLE */
        }
        public static class HostPacingProbe {
            private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
            private static void Issue(HostTickPacer pacer,double now,double interval) {
                Check(pacer.IsDue(now),"expected due at "+now);pacer.RecordIssued(now,interval);
                Check(!pacer.IsDue(now),"one timestamp issued more than one tick");
            }
            public static void Run() {
                foreach(float plan in new[]{0.0171f,0.133f,1f/60f,4f/60f,0.05f})
                    foreach(int fps in new[]{30,60,144})RegularFrames(plan,fps);
                JitteredFrames();ColdStartAndSuspension();StallDebtIsBounded();IntervalChanges();InvalidInputs();
                ProductionBeginKeepsHoldAndPlanIdentity();ProductionPeerBackpressure();ProductionResetClearsDebt();ProductionSuspensionKeepsLeases();
                PacingReloadProbe.Run();
            }
            private static void RegularFrames(float plan,int fps) {
                var pacer=new HostTickPacer();double interval=plan*1000.0;int count=0,frames=fps*60;
                for(int frame=0;frame<frames;frame++) {
                    double now=frame*1000.0/fps;
                    if(!pacer.IsDue(now))continue;
                    Issue(pacer,now,interval);count++;
                }
                double expected=Math.Min(frames,Math.Ceiling(60000.0/interval));
                Check(Math.Abs(count-expected)<=1,"frame remainder was lost: plan="+plan+" fps="+fps+" ticks="+count+" expected="+expected);
                Check(count<=frames,"pacer exceeded one tick per rendered frame");
            }
            private static void JitteredFrames() {
                var pacer=new HostTickPacer();double[] frameTimes={13,20,15,22,17,16};
                double now=0,interval=0.05f*1000.0;int frame=0,count=0;
                while(now<60000) {
                    if(pacer.IsDue(now)){Issue(pacer,now,interval);count++;}
                    now+=frameTimes[frame++%frameTimes.Length];
                }
                Check(Math.Abs(count-60000/interval)<=1,"jittered frames lost elapsed time");
            }
            private static void ColdStartAndSuspension() {
                var pacer=new HostTickPacer();Issue(pacer,5000,100);
                Check(!pacer.IsDue(5099),"cold start banked process startup time");
                pacer.Suspend();Check(!pacer.IsDue(5000),"suspension bypassed same-timestamp guard");
                Issue(pacer,15000,100);
                Check(!pacer.IsDue(15001) && !pacer.IsDue(15099),"intentional hold left catch-up debt");
                Issue(pacer,15100,100);
            }
            private static void StallDebtIsBounded() {
                var pacer=new HostTickPacer();Issue(pacer,0,100);Issue(pacer,100,100);Issue(pacer,200,100);
                Issue(pacer,5200,100); // five seconds of unintentional frame stall
                bool duplicate=false;try{pacer.RecordIssued(5200,100);}catch(InvalidOperationException){duplicate=true;}
                Check(duplicate,"stall allowed two ticks at one timestamp");
                Issue(pacer,5216.666667,100); // at most one retained tick of debt
                Check(!pacer.IsDue(5233.333334) && !pacer.IsDue(5299.999),"stall kept unbounded catch-up debt");
                Issue(pacer,5300,100);
                Check(!pacer.IsDue(5399.999),"pacer failed to settle after bounded catch-up");
            }
            private static void IntervalChanges() {
                var pacer=new HostTickPacer();Issue(pacer,0,100);
                Issue(pacer,150,200);
                Check(!pacer.IsDue(349.999),"larger peer interval was shortened by old remainder");
                Issue(pacer,350,100);
                Check(!pacer.IsDue(449.999),"smaller interval issued early");
                Issue(pacer,460,100);
                Check(!pacer.IsDue(549.999) && pacer.IsDue(550),"stable interval lost its frame remainder");
            }
            private static void InvalidInputs() {
                foreach(double now in new[]{-1,double.NaN,double.PositiveInfinity,double.NegativeInfinity}) {
                    bool rejected=false;try{new HostTickPacer().IsDue(now);}catch(ArgumentOutOfRangeException){rejected=true;}
                    Check(rejected,"invalid clock reading was accepted");
                }
                foreach(double interval in new[]{0,-1,double.NaN,double.PositiveInfinity}) {
                    bool rejected=false;try{new HostTickPacer().RecordIssued(0,interval);}catch(ArgumentOutOfRangeException){rejected=true;}
                    Check(rejected,"invalid interval was accepted");
                }
                var pacer=new HostTickPacer();Issue(pacer,100,20);
                Check(!pacer.IsDue(99),"backward clock reading was accepted");
            }
            private static void ProductionBeginKeepsHoldAndPlanIdentity() {
                var authority=new Authority();var hold=new HoldGate();var loop=new HostSimulationLoop(authority,hold);
                var plan=new CanonicalNativeStepPlan(0.0171f);var armed=new NativeSimulationInvocation.ArmedCanonicalPlan(plan);
                void Tick(double now) {
                    loop.Clock.Now=now;var result=loop.Begin(armed) as SimulationTickStart.Execute;
                    Check(result!=null && ReferenceEquals(result.Lease.NativeStepPlan,plan),"production loop replaced the armed plan");
                    bool duplicateLease=false;try{loop.Begin(armed);}catch(InvalidOperationException){duplicateLease=true;}
                    Check(duplicateLease,"production loop issued overlapping leases");loop.CompleteForTest();
                    Check(loop.Begin(armed) is SimulationTickStart.Skip,"production loop issued twice at one timestamp");
                }
                Tick(0);loop.Clock.Now=1000.0/60;Check(loop.Begin(armed) is SimulationTickStart.Skip,"production loop ran before due");
                Tick(2000.0/60);Tick(50);Check(authority.Calls==3,"production loop did not preserve frame remainder");
                hold.Hold=true;loop.Clock.Now=5000;int reads=hold.Reads;
                Check(loop.Begin(armed) is SimulationTickStart.Skip && hold.Reads==reads && authority.Calls==3,"hold no longer precedes pacing and authority");
                hold.Hold=false;Tick(5000);loop.Clock.Now=5001;
                Check(loop.Begin(armed) is SimulationTickStart.Skip,"production hold did not clear old timing debt");
                loop.Clock.Now=10000;Check(loop.Begin(new NativeSimulationInvocation.OrdinaryNativeCall()) is SimulationTickStart.Skip,"unarmed call advanced host");
                Tick(10000);loop.Clock.Now=10001;
                Check(loop.Begin(armed) is SimulationTickStart.Skip,"unarmed load did not clear old timing debt");
            }
            private static void ProductionPeerBackpressure() {
                var hold=new HoldGate{Pacing=new HostPeerPacing{HasReports=true,SlowestFrameMicroseconds=1000000,WorstTicksBehind=120}};
                var loop=new HostSimulationLoop(new Authority(),hold);
                var armed=new NativeSimulationInvocation.ArmedCanonicalPlan(new CanonicalNativeStepPlan(0.0171f));
                Check(loop.Begin(armed) is SimulationTickStart.Execute,"initial peer-paced tick did not execute");loop.CompleteForTest();
                loop.Clock.Now=68;Check(loop.Begin(armed) is SimulationTickStart.Skip,"peer slowdown budget was bypassed");
                loop.Clock.Now=68.5;Check(loop.Begin(armed) is SimulationTickStart.Execute,"existing four-times peer slowdown ceiling changed");
                var advisory=new HostSimulationLoop(new Authority(),new HoldGate{ThrowOnRead=true});
                Check(advisory.Begin(armed) is SimulationTickStart.Execute,"advisory peer pacing failure became terminal");advisory.CompleteForTest();
                advisory.Clock.Now=17.2;Check(advisory.Begin(armed) is SimulationTickStart.Execute,"advisory failure altered the native plan budget");
            }
            private static void ProductionResetClearsDebt() {
                foreach(int activeMode in new[]{0,1,2}) {
                    var authority=new Authority{ThrowOnAbort=activeMode==2};
                    var loop=new HostSimulationLoop(authority,new HoldGate());
                    var plan=new CanonicalNativeStepPlan(0.1f);var armed=new NativeSimulationInvocation.ArmedCanonicalPlan(plan);
                    var previous=(SimulationTickStart.Execute)loop.Begin(armed);
                    if(activeMode==0)loop.Complete(previous.Lease);
                    bool abortFailed=false;
                    try{loop.ResetSession();}catch(ApplicationException){abortFailed=true;}
                    Check(abortFailed==(activeMode==2),"reset changed the active abort failure behavior");
                    loop.Clock.Now=5000;
                    if(activeMode!=0) {
                        bool staleBlocked=false;try{loop.Begin(armed);}catch(InvalidOperationException){staleBlocked=true;}
                        Check(staleBlocked,"reset discarded the stale lease guard");
                        loop.Complete(previous.Lease);
                        Check(authority.Completed==0 && authority.Aborted==1,"stale completion completed the old authority tick twice");
                    }
                    var next=loop.Begin(armed) as SimulationTickStart.Execute;
                    Check(next!=null && ReferenceEquals(next.Lease.NativeStepPlan,plan),"reset did not start the next session with its exact plan");
                    loop.Complete(next.Lease);
                    loop.Clock.Now=5016;
                    Check(loop.Begin(armed) is SimulationTickStart.Skip,"reset leaked old-session debt into the next session");
                    loop.Clock.Now=5100.1;
                    Check(loop.Begin(armed) is SimulationTickStart.Execute,"reset prevented the next normally paced tick");
                }
            }
            private static void ProductionSuspensionKeepsLeases() {
                foreach(bool stale in new[]{false,true}) {
                    var authority=new Authority();var loop=new HostSimulationLoop(authority,new HoldGate());
                    var armed=new NativeSimulationInvocation.ArmedCanonicalPlan(new CanonicalNativeStepPlan(0.1f));
                    var previous=(SimulationTickStart.Execute)loop.Begin(armed);
                    if(stale)loop.ResetSession();
                    loop.SuspendPacing();loop.Clock.Now=5000;
                    bool leaseBlocked=false;try{loop.Begin(armed);}catch(InvalidOperationException){leaseBlocked=true;}
                    Check(leaseBlocked,"pacing-only suspension erased an active/stale lease");
                    loop.Complete(previous.Lease);
                    Check(authority.Completed==(stale?0:1) && authority.Aborted==(stale?1:0),
                        "pacing-only suspension changed lease completion behavior");
                    Check(loop.Begin(armed) is SimulationTickStart.Execute,"pacing-only suspension blocked reload resume");
                    loop.CompleteForTest();loop.Clock.Now=5016;
                    Check(loop.Begin(armed) is SimulationTickStart.Skip,"pacing-only suspension retained reload debt");
                }
            }
        }
        """;
}
