namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalGameplayPauseRegressionTests
{
    // Only the external engine, lease service and layout leaves are fakes. The
    // pause gate, ordered speed commit, postfix, snapshot and hash code below
    // are extracted from production, so restoring the old UI-only pause fails.
    private const string Fixture = """
        using System;
        using System.IO;
        using System.Text;
        using System.Linq;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Reflection;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        using Simulation = ONI_Together.Multiplayer.GameBridge.Native.Simulation;

        public static class Trace {
            public static readonly List<string> Events = new List<string>();
            public static void Add(string value) => Events.Add(value);
            public static void Expect(params string[] expected) {
                if (!Events.SequenceEqual(expected)) throw new Exception("execution order: " + string.Join(",",Events));
                Events.Clear();
            }
        }
        public enum GameplaySpeed { Paused=0, Normal=1, Fast=2 }
        public sealed class GameplaySpeedCommit { public GameplaySpeed Speed; public bool PreservePause; }
        public sealed class SpeedControlScreen {
            public static SpeedControlScreen Instance = new SpeedControlScreen();
            public int PauseCount { get; private set; }
            public bool IsPaused => PauseCount>0; public int Speed = 1;
            public void Pause(bool ignored) { PauseCount++; }
            public void Unpause(bool ignored) {
                if(PauseCount==0)throw new Exception("pause hold underflow");
                PauseCount--;
            }
            public void TogglePause(bool ignored) { if(IsPaused)Unpause(ignored);else Pause(ignored); }
            public void SetSpeed(int speed) { Speed=speed; }
        }
        public sealed class SpeedPort {
            private void Execute(string id, Action operation) => operation();
            /* SPEED_APPLY */
        }
        public sealed class Game {
            public static Game Instance = new Game();
            public float simDeltaTime=0.125f; public int simSubTick=3;
            public bool hasFirstSimTickRun=true;
            public int PhysicsSteps,FlushCount; public float WorldClock,LastDelta;
            public bool PendingNativeReadback=true;
            public void Physics(float dt) {
                LastDelta=dt;
                if(dt==0f) {
                    FlushCount++;PendingNativeReadback=false;Trace.Add("flush");return;
                }
                PhysicsSteps++;WorldClock+=dt;PendingNativeReadback=true;Trace.Add("physics");
            }
        }
        public sealed class SimulationTickLease { }
        public abstract class SimulationTickStart {
            public sealed class PassThrough : SimulationTickStart { }
            public sealed class Skip : SimulationTickStart { }
            public sealed class Execute : SimulationTickStart {
                public readonly SimulationTickLease Lease;
                public Execute(SimulationTickLease lease) { Lease=lease; }
            }
        }
        public sealed class NativePreGenerationNativeTickCapture { }
        public sealed class NativeSimEveryTickPatchState {
            public SimulationTickLease SimulationLease;
            public NativePreGenerationNativeTickCapture PreGenerationCapture;
            public NativeSimEveryTickPatchState(SimulationTickLease lease,NativePreGenerationNativeTickCapture capture) {
                SimulationLease=lease;PreGenerationCapture=capture;
            }
        }
        public sealed class TickService {
            public Action Commands; public SimulationTickLease Active; public int Completed;
            public int Mode; // canonical, ordinary, unavailable
            public SimulationTickStart BeginSimEveryTick(ref float dt) {
                if(Mode==1)return new SimulationTickStart.PassThrough();
                if(Mode==2)return new SimulationTickStart.Skip();
                if(Active!=null)throw new Exception("pause stranded the previous lease");
                Trace.Add("commands");Commands?.Invoke();Commands=null;
                Active=new SimulationTickLease(); return new SimulationTickStart.Execute(Active);
            }
            public void CompleteSimEveryTick(SimulationTickLease lease) {
                if(!ReferenceEquals(Active,lease))throw new Exception("completion lost lease identity");
                Trace.Add("complete");Active=null;Completed++;
            }
            public void AbortSimEveryTick(SimulationTickLease lease,Exception failure)
                => throw new Exception("healthy shared-pause fixture unexpectedly reached terminal abort");
        }
        public sealed class PreGenerationService {
            public NativePreGenerationNativeTickCapture BeginOrdinaryInvocation(float dt) {
                Trace.Add("ordinary.begin");return new NativePreGenerationNativeTickCapture();
            }
            public void Commit(NativePreGenerationNativeTickCapture capture) => Trace.Add("ordinary.commit");
        }
        public sealed class InstalledCallbackRuntime {
            public TickService Simulation = new TickService();
            public PreGenerationService PreGenerationTicks = new PreGenerationService();
        }
        public static class CanonicalRandomWindowObservation {
            public static void BeginTick()=>Trace.Add("random.begin");
        }
        public static class CanonicalCarriedTrackerClock {public static void Drive()=>Trace.Add("trackers");}
        public static class CanonicalComponentLifecycle {
            public static bool Open;
            public static void Begin(){ if(Open)throw new Exception("lifecycle already open");Open=true;Trace.Add("lifecycle.begin"); }
            public static void End(){ if(!Open)throw new Exception("lifecycle not open");Open=false;Trace.Add("lifecycle.end"); }
        }
        namespace Diagnostics { public static class RuntimeTelemetry {
            public const string PhaseNativeSim="nativeSim";
            public static void RecordPhase(string name,long stamp) { if(stamp<=0)throw new Exception("missing timing origin");Trace.Add("telemetry"); }
        } }
        public static class NativeHarmonyBootstrap {
            public static InstalledCallbackRuntime Runtime=new InstalledCallbackRuntime();
            private static InstalledCallbackRuntime RequireRuntime()=>Runtime;
            // This fixture exercises healthy shared pause, not terminal teardown.
            // The real terminal branches are executed by the dedicated barrier fixture.
            private static bool TerminalWorldBlocksSimulation()=>false;
            private static Exception _terminalFailure=new Exception("inactive terminal fixture");
            private static void LogPatchCleanupFailure(string name,Exception error)
                => throw new Exception("healthy pause fixture attempted terminal cleanup",error);
            private const int NativeFrameSubStep=-1;
            private static long NativeSimEveryTickStamp;
            private static void SeedCanonicalRandom(int step)=>Trace.Add("seed");
            private static void CloseFinalCanonicalRandomWindow()=>Trace.Add("random.close");
            private static void DriveCanonicalUtilityInputs(float dt)=>Trace.Add("utilities");
            private static void DriveCanonicalCellChanges()=>Trace.Add("cells");
            private static void ReverseSimEveryTick(Game game,float dt)=>game.Physics(dt);
            /* PATCH_METHODS */
        }
        public sealed class ImmutablePayload {
            private readonly byte[] bytes;
            public ImmutablePayload(byte[] input){bytes=(byte[])input.Clone();}
            public byte[] ToArray()=>(byte[])bytes.Clone(); public int Length=>bytes.Length;
        }
        /* STATE_CLASS */
        /* PLAN_CLASS */
        /* SNAPSHOT_CLASS */
        /* GENERATION_STRUCT */
        public sealed class NativeLayoutManifest {
            public CanonicalEpochGeneration CanonicalGeneration=>new CanonicalEpochGeneration(1);
            public string AssemblyFingerprint=>"pause-fixture-assembly";
            public NativeLayoutCursorState CursorState=>new NativeLayoutCursorState();
            public ImmutablePayload CanonicalBody=>new ImmutablePayload(new byte[]{42});
            public static NativeLayoutManifest DecodeCanonical(ImmutablePayload payload,NativeLayoutCursorState cursor) {
                if(!payload.ToArray().SequenceEqual(new byte[]{42}))throw new InvalidDataException("bad fake manifest");
                return new NativeLayoutManifest();
            }
            public void RequireSameIdentity(NativeLayoutManifest other) {
                if(other.CanonicalGeneration!=CanonicalGeneration || other.AssemblyFingerprint!=AssemblyFingerprint)
                    throw new InvalidOperationException("layout identity mismatch");
            }
        }
        public sealed class NativeLayoutCursorState {
            public ImmutablePayload Payload=>new ImmutablePayload(new byte[]{43});
            public bool HasSameShape(NativeLayoutCursorState other)=>other!=null;
            public static NativeLayoutCursorState Decode(ImmutablePayload payload) {
                if(!payload.ToArray().SequenceEqual(new byte[]{43}))throw new InvalidDataException("bad fake cursor");
                return new NativeLayoutCursorState();
            }
        }
        /* LAYOUT_CODEC */
        public sealed class ClientLayoutPort {
            private readonly object _gate=new object();
            private readonly string _assemblyFingerprint;
            private NativeLayoutManifest _current;
            public NativeLayoutManifest Current=>_current;
            public ClientLayoutPort(string fingerprint="pause-fixture-assembly"){_assemblyFingerprint=fingerprint;}
            /* REQUIRE_CLIENT_LAYOUT */
        }
        public sealed class Layout {
            public void ValidateCursorShape(NativeLayoutManifest manifest,NativeLayoutCursorState cursors) { }
        }
        public static class NativeIdentity {public static void WriteCanonicalCraftState(BinaryWriter writer){writer.Write(1);writer.Write(0);writer.Write(0);}}
        public sealed class StatePort {
            private readonly object _gate=new object();
            private readonly Layout _layout=new Layout();
            private object _activeLease=null;
            private CanonicalNativeStepPlan _armedPlan=null;
            private CanonicalNativeStepPlan _currentPlan=new CanonicalNativeStepPlan(1,0.125f);
            private readonly FieldInfo _simDeltaTime=typeof(Game).GetField("simDeltaTime");
            private readonly FieldInfo _simSubTick=typeof(Game).GetField("simSubTick");
            private readonly FieldInfo _hasFirstSimTickRun=typeof(Game).GetField("hasFirstSimTickRun");
            private Game RequireGame()=>Game.Instance;
            private NativeLayoutManifest RequireCanonicalCursorProof()=>new NativeLayoutManifest();
            private NativeLayoutCursorState CaptureLiveCursorState(NativeLayoutManifest manifest)=>new NativeLayoutCursorState();
            private void RestoreCursorState(NativeLayoutCursorState state) { }
            private void InvalidateCursorHashCache() { }
            public byte[] Hash()=>CaptureSimStepState().ToArray();
            /* STATE_CONSTANTS */
            /* STATE_METHODS */
        }
        public static class PauseProbe {
            private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
            private static void Speed(GameplaySpeed speed) => new SpeedPort().Apply(new GameplaySpeedCommit{Speed=speed});
            private static void Tick() {
                float dt=0.125f;
                bool advance=NativeHarmonyBootstrap.SimEveryTickPrefix(ref dt,out var state);
                if(advance)Game.Instance.Physics(dt);
                NativeHarmonyBootstrap.SimEveryTickPostfix(ref state);
                Check(state==null,"postfix retained patch state");
                Check(!CanonicalComponentLifecycle.Open,"paused lifecycle remained open");
            }
            public static void Run() {
                CanonicalGameplayPause.Reset();
                var sim=NativeHarmonyBootstrap.Runtime.Simulation;
                sim.Commands=()=>Speed(GameplaySpeed.Paused);
                for(int i=0;i<3;i++) {
                    Tick();
                    Trace.Expect("commands","random.begin","seed","lifecycle.begin","flush","telemetry","lifecycle.end","random.close","complete");
                    Check(Game.Instance.PhysicsSteps==0 && Game.Instance.WorldClock==0,"paused tick advanced world physics/clock");
                    Check(Game.Instance.FlushCount==i+1 && Game.Instance.LastDelta==0f
                        && !Game.Instance.PendingNativeReadback,"paused tick did not flush the native pipeline with zero delta");
                    Check(sim.Completed==i+1 && sim.Active==null,"pause blocked command completion or acknowledgement");
                }
                Check(CanonicalGameplayPause.IsPaused && SpeedControlScreen.Instance.IsPaused,"committed pause did not update canonical and UI state");
                sim.Commands=()=>Speed(GameplaySpeed.Fast);
                Tick();
                Trace.Expect("commands","random.begin","seed","lifecycle.begin","utilities","trackers","cells","physics","telemetry","lifecycle.end","random.close","complete");
                Check(!CanonicalGameplayPause.IsPaused && !SpeedControlScreen.Instance.IsPaused && SpeedControlScreen.Instance.Speed==2,"resume commit lost shared speed");
                Check(Game.Instance.PhysicsSteps==1 && sim.Completed==4,"resume was blocked behind the paused tick");
                Check(Game.Instance.LastDelta==0.125f && Game.Instance.FlushCount==3,
                    "resume did not restore the canonical simulation delta");

                // Local UI pause can come from a modal. It must not replace the
                // ordered shared value as the simulation's authority.
                SpeedControlScreen.Instance.Pause(false);
                Tick();
                Check(Game.Instance.PhysicsSteps==2,"local dialog pause stopped canonical physics");
                Trace.Events.Clear();
                Speed(GameplaySpeed.Paused);
                NativeHarmonyBootstrap.InvokeOriginalSimEveryTick(0.125f);
                Check(Game.Instance.PhysicsSteps==2,"reverse replay bypassed canonical pause");
                Check(Game.Instance.FlushCount==4 && Game.Instance.LastDelta==0f
                    && !Game.Instance.PendingNativeReadback,"paused reverse replay left native readback pending");
                Trace.Expect("flush");
                Speed(GameplaySpeed.Normal);
                NativeHarmonyBootstrap.InvokeOriginalSimEveryTick(0.125f);
                Check(Game.Instance.PhysicsSteps==3,"reverse replay did not resume");
                Check(Game.Instance.LastDelta==0.125f,"reverse replay resume lost the canonical simulation delta");
                Trace.Expect("physics");
                Check(SpeedControlScreen.Instance.PauseCount==1,"shared resume consumed the local dialog pause hold");
                SpeedControlScreen.Instance.Unpause(false);
                VerifySharedPauseHolds();

                CanonicalGameplayPause.Set(true);
                sim.Mode=1;Tick();
                Trace.Expect("ordinary.begin","physics","ordinary.commit");
                sim.Mode=2;Tick();Trace.Expect();sim.Mode=0;
                VerifySnapshot();
                CanonicalGameplayPause.Reset();
                Check(!CanonicalGameplayPause.IsPaused,"session reset retained gameplay pause");
            }
            private static void VerifySharedPauseHolds() {
                CanonicalGameplayPause.Reset();
                var screen=SpeedControlScreen.Instance=new SpeedControlScreen();
                screen.Pause(false);
                Check(screen.PauseCount==1,"local dialog did not acquire its pause hold");
                Speed(GameplaySpeed.Paused);
                Check(screen.PauseCount==2 && CanonicalGameplayPause.IsPaused,
                    "shared pause did not acquire a separate hold alongside the local dialog");
                Speed(GameplaySpeed.Paused);
                Check(screen.PauseCount==2,"repeated shared pause acquired an extra hold");
                screen.Unpause(false);
                Check(screen.PauseCount==1 && screen.IsPaused && CanonicalGameplayPause.IsPaused,
                    "closing the local dialog released the shared pause hold");
                Speed(GameplaySpeed.Normal);
                Check(screen.PauseCount==0 && !screen.IsPaused && !CanonicalGameplayPause.IsPaused,
                    "shared resume failed to release its remaining hold");

                // Reversing the release order must also preserve ownership:
                // resume releases the shared hold while the dialog stays open.
                screen.Pause(false);
                Speed(GameplaySpeed.Paused);
                Speed(GameplaySpeed.Fast);
                Check(screen.PauseCount==1 && screen.IsPaused && !CanonicalGameplayPause.IsPaused,
                    "shared resume consumed the still-open dialog's hold");
                Speed(GameplaySpeed.Normal);
                Check(screen.PauseCount==1,"repeated shared resume consumed a local hold");
                screen.Unpause(false);
                Check(screen.PauseCount==0,"dialog hold was leaked after shared resume");
            }
            private static void VerifySnapshot() {
                var port=new StatePort();
                CanonicalGameplayPause.Set(true);
                var paused=port.CaptureNativeSimulationState();byte[] pausedHash=port.Hash();
                Check(paused.SchemaVersion==5,"pause snapshot schema was not advanced");
                CanonicalGameplayPause.Set(false);
                var running=port.CaptureNativeSimulationState();byte[] runningHash=port.Hash();
                VerifyClientLayoutEnvelope(paused);
                VerifyClientLayoutEnvelope(running);
                Check(!pausedHash.SequenceEqual(runningHash),"shared pause is absent from simulation hash");
                Check(!paused.Payload.ToArray().SequenceEqual(running.Payload.ToArray()),"shared pause is absent from native snapshot");
                port.RestoreNativeSimulationState(paused);
                Check(CanonicalGameplayPause.IsPaused && port.Capture().GameplayPaused,"snapshot did not restore canonical pause");
                Check(pausedHash.SequenceEqual(port.Hash()),"paused snapshot roundtrip changed native state hash");
                port.RestoreNativeSimulationState(running);
                Check(!CanonicalGameplayPause.IsPaused && runningHash.SequenceEqual(port.Hash()),"running snapshot roundtrip retained pause");
                byte[] bad=paused.Payload.ToArray();bad[sizeof(float)+sizeof(int)+sizeof(byte)]=2;
                bool rejected=false;
                try{port.RestoreNativeSimulationState(new NativeSimulationState(paused.SchemaVersion,new ImmutablePayload(bad)));}
                catch(InvalidDataException){rejected=true;}
                Check(rejected,"malformed pause flag was accepted as true");
                Check(!CanonicalGameplayPause.IsPaused,"invalid snapshot changed canonical pause before rejection");
                CanonicalGameplayPause.Set(true);
                port.AbandonArmedPlanForWorldLoad();
                Check(CanonicalGameplayPause.IsPaused,"world-load arm release erased the pause before rollback capture");
                port.Clear();
                Check(!CanonicalGameplayPause.IsPaused,"session disposal leaked pause into the next session");
            }
            private static void VerifyClientLayoutEnvelope(NativeSimulationState snapshot) {
                // Feed the production simulation encoder straight into both
                // production layout readers. This catches divergent envelope
                // offsets even when the simulation decoder still roundtrips.
                NativeLayoutSnapshotCodec.DecodeNativeStateLayout(snapshot.Payload,out var manifest,out var cursors);
                Check(manifest.CanonicalGeneration.Value==1 && manifest.CursorState.HasSameShape(cursors),
                    "client envelope decoder lost the layout following the pause flag");
                var client=new ClientLayoutPort();
                var adopted=client.RequireClientLayout(new CanonicalEpochGeneration(1),snapshot);
                Check(ReferenceEquals(client.Current,adopted),"client layout did not adopt the decoded manifest");

                byte[] bad=snapshot.Payload.ToArray();bad[sizeof(float)+sizeof(int)+sizeof(byte)]=2;
                var malformed=new NativeSimulationState(snapshot.SchemaVersion,new ImmutablePayload(bad));
                ExpectInvalidData(()=>NativeLayoutSnapshotCodec.DecodeNativeStateLayout(malformed.Payload,out _,out _),
                    "layout envelope accepted a malformed pause flag");
                var rejectedClient=new ClientLayoutPort();
                ExpectInvalidData(()=>rejectedClient.RequireClientLayout(new CanonicalEpochGeneration(1),malformed),
                    "client layout adoption accepted a malformed pause flag");
                Check(rejectedClient.Current==null,"malformed envelope mutated client layout before rejection");
                ExpectInvalidData(()=>rejectedClient.RequireClientLayout(new CanonicalEpochGeneration(1),
                    new NativeSimulationState(4,snapshot.Payload)),"client layout accepted the old snapshot schema");
                Check(rejectedClient.Current==null,"old snapshot schema mutated client layout before rejection");
                bool wrongGeneration=false;
                try{rejectedClient.RequireClientLayout(new CanonicalEpochGeneration(2),snapshot);}
                catch(InvalidOperationException){wrongGeneration=true;}
                Check(wrongGeneration && rejectedClient.Current==null,"client layout accepted another generation");
                var wrongAssembly=new ClientLayoutPort("different-assembly");bool rejectedAssembly=false;
                try{wrongAssembly.RequireClientLayout(new CanonicalEpochGeneration(1),snapshot);}
                catch(InvalidOperationException){rejectedAssembly=true;}
                Check(rejectedAssembly && wrongAssembly.Current==null,"client layout accepted another assembly");
            }
            private static void ExpectInvalidData(Action action,string message) {
                bool rejected=false;
                try{action();}catch(InvalidDataException){rejected=true;}
                Check(rejected,message);
            }
        }
        """;
}
