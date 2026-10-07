namespace ONI_Together.HeadlessTests;

internal static partial class NativeTerminalSimulationBarrierRegressionTests
{
    private const string Fixture = """
        using System;
        using ONI_Together.Multiplayer.GameBridge.Simulation;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
        using ONI_Together.Multiplayer.Integration.Bootstrap;
        using ONI_Together.Multiplayer.Integration.Runtime;
        using ONI_Together.Multiplayer.Common.Session;
        using ONI_Together.Multiplayer.Common.Protocol;
        public sealed class Game { public static Game Instance; }
        public sealed class SpeedControlScreen {
            public static SpeedControlScreen Instance; public int Holds; public bool Throws;
            public bool IsPaused=>Holds>0;
            public void Pause(bool sound=false,bool crashed=false){if(Throws)throw new Exception("UI unavailable");Holds++;}
        }
        public sealed class ModTerminalException:Exception { }
        namespace ONI_Together.Multiplayer.Common.Session {
            public readonly record struct CanonicalEpochGeneration(long Value);
        }
        namespace ONI_Together.Multiplayer.Common.Protocol { public sealed class CanonicalNativeStepPlan { } }
        namespace ONI_Together.Multiplayer.GameBridge.Simulation {
            public interface ISimulationLoopSink {SimulationTickStart Begin(NativeSimulationInvocation i);void Complete(SimulationTickLease l);void Abort(SimulationTickLease l,Exception e);}
            public interface INativeExecutionCompletionPort {void CompleteNativeExecution(SimulationTickLease l);}
            public abstract class NativeSimulationInvocation {
                public sealed class OrdinaryNativeCall:NativeSimulationInvocation {}
                public sealed class ArmedCanonicalPlan:NativeSimulationInvocation {public CanonicalNativeStepPlan Plan;}
            }
            public sealed class SimulationTickLease {public CanonicalEpochGeneration CanonicalGeneration;}
            public abstract class SimulationTickStart {
                public sealed class PassThrough:SimulationTickStart {}
                public sealed class Skip:SimulationTickStart {}
                public sealed class Execute:SimulationTickStart { public SimulationTickLease Lease;public Execute(SimulationTickLease l){Lease=l;} }
            }
        }
        namespace ONI_Together.Multiplayer.Integration.Runtime {
            public sealed class ProductionSessionActivationOwner {
                public bool Recover; public bool Automatic=true; public int Calls; public Exception Failure;
                public bool RequestRecovery(Exception failure) {
                    Calls++;Failure=failure;if(!Recover)return false;
                    SessionRecovery.Request("probe-recovery",Automatic);return true;
                }
            }
            public sealed class GenerationSimulationDriver:ISimulationLoopSink,INativeExecutionCompletionPort {
                public SimulationTickStart Begin(NativeSimulationInvocation i)=>new SimulationTickStart.Skip();
                public void Complete(SimulationTickLease l){}public void Abort(SimulationTickLease l,Exception e){}
                public void CompleteNativeExecution(SimulationTickLease l){}
            }
            public class GenerationSimulationAggregate {
                public CanonicalEpochGeneration CanonicalGeneration;public GenerationSimulationDriver Driver;public CanonicalNativeStepPlan GenesisPlan;
            }
            public sealed class GenesisSimulationAggregate:GenerationSimulationAggregate {}
        }
        namespace ONI_Together.Multiplayer.Integration.Bootstrap {
            public static class MultiplayerRuntimeBootstrap {
                public static object Activation;
                public static bool TryReadSessionActivation(out object activation){activation=Activation;return activation!=null;}
            }
        }
        namespace ONI_Together.Multiplayer.Diagnostics {
            public static class ProductionLog {public static void Log(string s){}public static void Debug(string s){}public static void LogWarning(string s){} }
            public static class RuntimeTelemetry {public static void NoteUpdateStart(long t){} }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            public sealed class NativePreGenerationNativeTickCapture {}
            public sealed class NativeSimEveryTickPatchState {
                public SimulationTickLease Lease; public NativeSimEveryTickPatchState(SimulationTickLease l,NativePreGenerationNativeTickCapture c){Lease=l;}
            }
            public static class CanonicalGameplayPause {public static bool IsPaused;}
            public static class CanonicalRandomWindowObservation {public static void BeginTick(){} }
            public static class CanonicalCarriedTrackerClock {public static void Drive(){} }
            public static class CanonicalComponentLifecycle {public static void Begin(){} }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
            public sealed class FakeSimulation {
                public GenerationSimulationLoopBindingSlot Slot=new();public int Begins,Aborts;public Action DuringBegin;public Exception AbortedBecause;
                public SimulationTickLease Active;public bool ExecuteAfterFault;public bool AbortThrows;
                public SimulationTickStart BeginSimEveryTick(ref float dt){Begins++;DuringBegin?.Invoke();
                    if(ExecuteAfterFault){Active=new SimulationTickLease();return new SimulationTickStart.Execute(Active);}
                    return Slot.Begin(new NativeSimulationInvocation.OrdinaryNativeCall());}
                public void AbortSimEveryTick(SimulationTickLease l,Exception e){
                    if(!ReferenceEquals(l,Active)||e==null)throw new Exception("wrong lease/reason");
                    Aborts++;AbortedBecause=e;Active=null;if(AbortThrows)throw new Exception("injected cleanup failure");}
            }
            public sealed class FakePreTicks {public int Calls;public NativePreGenerationNativeTickCapture BeginOrdinaryInvocation(float dt){Calls++;return null;} }
            public sealed class FakeRuntime {public FakeSimulation Simulation=new();public FakePreTicks PreGenerationTicks=new();}
            public sealed partial class NativeHarmonyBootstrap {
                internal static FakeRuntime _runtime;private static int NativeFrameSubStep;private static long NativeSimEveryTickStamp;
                private static FakeRuntime RequireRuntime()=>_runtime??throw new Exception("runtime missing");
                private static void SeedCanonicalRandom(int x){}private static void DriveCanonicalUtilityInputs(float d){}private static void DriveCanonicalCellChanges(){}
                private static bool IsModFailure(Exception e)=>e is ModTerminalException;
                private static void TryLogPatchFailure(string n,Exception e){}private static void LogPatchCleanupFailure(string n,Exception e){}
                private static void TryTerminateFailedSession(string n){Probe.TerminateCalls++;Probe.Detach();}
                public static Exception InvokeFailure(Exception e)=>ContainModTerminalFailure(e,"probe");
            }
        }
        public static class Probe {
            public static int TerminateCalls;static readonly CanonicalEpochGeneration Gen=new(1);
            static void Check(bool b,string s){if(!b)throw new Exception(s);}
            public static void Detach(){var s=NativeHarmonyBootstrap._runtime.Simulation.Slot;s.BeginTerminating(Gen);s.ClearExact(Gen);}
            static void Setup(bool bound=true){SessionRecovery.Clear();MultiplayerRuntimeBootstrap.Activation=null;
                NativeHarmonyBootstrap.ResetTerminalWorldForNativeWorldLifecycle();Game.Instance=new Game();SpeedControlScreen.Instance=new();
                NativeHarmonyBootstrap._runtime=new();if(bound){var s=NativeHarmonyBootstrap._runtime.Simulation.Slot;s.BeginBinding(Gen);
                    s.BindGenesis(new GenesisSimulationAggregate{CanonicalGeneration=Gen,Driver=new(),GenesisPlan=new()});}}
            static bool Tick(){float dt=.1f;return NativeHarmonyBootstrap.SimEveryTickPrefix(ref dt,out var state);}
            public static void Run(){
                Setup(false);Check(Tick(),"ordinary singleplayer must run native original");
                Setup();Detach();Check(Tick(),"normal voluntary detach must pass ordinary native invocation");
                Setup();var cause=new ModTerminalException();NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);Detach();
                Check(NativeHarmonyBootstrap._runtime.Simulation.Slot.Begin(new NativeSimulationInvocation.OrdinaryNativeCall()) is SimulationTickStart.PassThrough,"real detached slot must reproduce ordinary fallback");
                for(int i=0;i<100;i++){Check(!Tick(),"terminal detached world passed through");NativeHarmonyBootstrap.GameUpdatePrefix(out _);}
                Check(SpeedControlScreen.Instance.Holds==1&&NativeHarmonyBootstrap._runtime.Simulation.Begins==0,"UI holds accumulated or old loop kept receiving terminal ticks");
                SpeedControlScreen.Instance.Holds=0;Check(!Tick(),"unpause must not defeat hard stop");NativeHarmonyBootstrap.GameUpdatePrefix(out _);Check(SpeedControlScreen.Instance.IsPaused,"pause projection not reasserted");
                // Missing or broken UI must never reopen native simulation.
                SpeedControlScreen.Instance=null;Check(!Tick(),"missing UI reopened world");SpeedControlScreen.Instance=new(){Throws=true};NativeHarmonyBootstrap.GameUpdatePrefix(out _);Check(!Tick(),"UI exception reopened world");
                NativeHarmonyBootstrap.ResetTerminalWorldForNativeWorldLifecycle();Game.Instance=new();SpeedControlScreen.Instance=new();Check(Tick(),"real new-world reset did not allow normal native work");
                Setup();var vanilla=new Exception("vanilla");Check(ReferenceEquals(vanilla,NativeHarmonyBootstrap.InvokeFailure(vanilla)),"vanilla exception swallowed");Detach();Check(Tick(),"vanilla failure armed mod terminal fence");
                Setup();TerminateCalls=0;Check(NativeHarmonyBootstrap.InvokeFailure(cause)==null&&TerminateCalls==1,"mod finalizer not contained/terminated once");Check(!Tick(),"mod finalizer lost latch during detach");
                // Fault during Begin may have already detached before the prefix returns.
                Setup();var sim=NativeHarmonyBootstrap._runtime.Simulation;sim.DuringBegin=()=>{NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);Detach();};
                Check(!Tick()&&sim.Begins==1,"after-Begin fault passed native original");
                foreach(bool throws in new[]{false,true}){Setup();sim=NativeHarmonyBootstrap._runtime.Simulation;sim.ExecuteAfterFault=true;sim.AbortThrows=throws;
                    sim.DuringBegin=()=>NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);
                    Check(!Tick()&&sim.Aborts==1&&sim.Active==null&&ReferenceEquals(sim.AbortedBecause,cause),"terminal Execute must abort exact lease with original cause");}
                // A later error must not overwrite the first incident's abort reason.
                Setup();sim=NativeHarmonyBootstrap._runtime.Simulation;sim.ExecuteAfterFault=true;sim.DuringBegin=()=>{
                    NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(new Exception("later"));};
                Check(!Tick()&&ReferenceEquals(sim.AbortedBecause,cause),"later cause replaced first failure");
                Setup(false);Game.Instance=null;NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);Game.Instance=new();Check(Tick(),"no-world fault poisoned new local world");
                Setup(false);var old=Game.Instance;NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(cause);Game.Instance=new();Check(Tick(),"old world token blocked a distinct new world");Game.Instance=old;Check(!Tick(),"loaded-world latch was cleared by generic world observation");
                VerifyRecoveryPhases();VerifyFailureRecoveryDispatch();
            }
            static void VerifyRecoveryPhases(){
                Setup(false);Check(SessionRecovery.Request("scheduled",true),"could not schedule recovery");
                Check(!Tick(),"scheduled recovery allowed unlatched native simulation");
                NativeHarmonyBootstrap.ResetTerminalWorldForNativeWorldLifecycle();Game.Instance=new();
                Check(!Tick(),"new world reset bypassed scheduled recovery barrier");
                NativeHarmonyBootstrap.GameUpdatePrefix(out _);Check(SpeedControlScreen.Instance.IsPaused,"scheduled recovery did not project pause");
                SessionRecovery.Pause("waiting for user");SpeedControlScreen.Instance.Holds=0;
                Check(!Tick(),"paused recovery allowed native simulation");
                NativeHarmonyBootstrap.GameUpdatePrefix(out _);Check(SpeedControlScreen.Instance.IsPaused,"paused recovery did not project pause");

                Setup(false);var old=Game.Instance;var failure=new ModTerminalException();
                NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(failure);
                Check(SessionRecovery.Request("restore",true)&&SessionRecovery.TryStartAttempt(),"recovery did not enter restoring");
                Check(SessionRecovery.Read().Phase==SessionRecoveryPhase.Restoring&&!Tick(),"restoring reopened the failed old world");
                Game.Instance=new();SpeedControlScreen.Instance=new();
                Check(Tick(),"restoring prevented new native world initialization");
                Game.Instance=old;Check(!Tick(),"new world observation cleared the old world's failure latch");
                SessionRecovery.Complete();Check(!Tick(),"recovery completion revived the failed old world");
            }
            static void VerifyFailureRecoveryDispatch(){
                Setup();TerminateCalls=0;var failure=new ModTerminalException();
                var owner=new ProductionSessionActivationOwner{Recover=true};MultiplayerRuntimeBootstrap.Activation=owner;
                Check(NativeHarmonyBootstrap.InvokeFailure(failure)==null&&owner.Calls==1
                    &&ReferenceEquals(owner.Failure,failure)&&TerminateCalls==0,
                    "handled recovery terminated session or lost original failure");
                Check(SessionRecovery.Read().Phase==SessionRecoveryPhase.Scheduled&&!Tick(),"handled recovery did not hold simulation");
                Setup();TerminateCalls=0;owner=new ProductionSessionActivationOwner{Recover=true,Automatic=false};
                MultiplayerRuntimeBootstrap.Activation=owner;
                Check(NativeHarmonyBootstrap.InvokeFailure(failure)==null&&TerminateCalls==0
                    &&SessionRecovery.Read().Phase==SessionRecoveryPhase.Paused&&!Tick(),"manual recovery pause fell through to teardown");
                Setup();TerminateCalls=0;owner=new ProductionSessionActivationOwner{Recover=false};MultiplayerRuntimeBootstrap.Activation=owner;
                Check(NativeHarmonyBootstrap.InvokeFailure(failure)==null&&owner.Calls==1&&TerminateCalls==1&&!Tick(),
                    "unhandled recovery did not use terminal fallback");
                Setup();TerminateCalls=0;MultiplayerRuntimeBootstrap.Activation=new object();
                Check(NativeHarmonyBootstrap.InvokeFailure(failure)==null&&TerminateCalls==1&&!Tick(),
                    "non-recovery activation did not use terminal fallback");
            }
        }
        """;
}
