namespace ONI_Together.HeadlessTests;

internal static partial class NativeWorldTransientStateRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using ONI_Together.Multiplayer.GameBridge.Native;
        using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

        namespace UnityEngine { public static class Time { public static float deltaTime => 0.01f; } }
        public enum SimHashes { Creature, Iron }
        public class Component {
            public Dictionary<Type, object> parts = new();
            public T GetComponent<T>() where T : class => parts.TryGetValue(typeof(T), out var value) ? value as T : null;
        }
        public class KPrefabID : Component {
            public int InstanceID; public bool conflicted, pendingDestruction;
            public string PrefabTag = "Minion";
            public override bool Equals(object value) => value is KPrefabID other && other.PrefabTag == PrefabTag;
            public override int GetHashCode() => PrefabTag.GetHashCode();
        }
        public class KPrefabIDTracker {
            static KPrefabIDTracker instance = new(); public static KPrefabIDTracker Get() => instance;
            public Dictionary<int, KPrefabID> entries = new();
            public KPrefabID GetInstance(int id) => entries.TryGetValue(id, out var value) ? value : null;
        }
        public class MinionIdentity : Component {}
        public class SimTemperatureTransfer : Component {}
        public class CreatureSimTemperatureTransfer : SimTemperatureTransfer {
            public static int refreshes;
            public void RefreshRegistration() => refreshes++;
        }
        public class DissolvingElementDiseaseEmitter : Component { public bool isActiveAndEnabled = true; }
        public class HandleVector<T> { public struct Handle { public int index; } }
        public class Game {
            public static Game Instance = new();
            public struct ComplexCallbackInfo<T> { public object callbackData; }
            public class CallbackManager {
                public Dictionary<int, ComplexCallbackInfo<int>> entries = new();
                public ComplexCallbackInfo<int> GetItem(HandleVector<ComplexCallbackInfo<int>>.Handle handle) => entries[handle.index];
            }
            public CallbackManager simComponentCallbackManager = new();
        }
        public class KComponents {
            public int cleanups, spawns;
            public void Spawn() => spawns++;
            public void CleanUp() => cleanups++;
            public void RenderEveryTick(float dt) {}
        }
        public class KComponentSpawn { public static KComponentSpawn instance = new(); public KComponents comps = new(); }
        public static class KComponentCleanUp {
            public static bool InCleanUpPhase;
            public static void SetInCleanUpPhase(bool value) => InCleanUpPhase = value;
        }
        public static class SimMessages {
            public record Sent(int Cell, SimHashes Element, int Mass, int Temperature, int Surface, int Thickness, int Ground, int Callback);
            public static List<Sent> sent = new();
            public static void AddElementChunk(int cell, SimHashes element, float mass, float temperature,
                float surface, float thickness, float ground, int callback) {
                if (!CanonicalElementChunkRegistration.Prefix(cell, element, mass, temperature, surface, thickness, ground, callback)) return;
                sent.Add(new(cell, element, BitConverter.SingleToInt32Bits(mass), BitConverter.SingleToInt32Bits(temperature),
                    BitConverter.SingleToInt32Bits(surface), BitConverter.SingleToInt32Bits(thickness), BitConverter.SingleToInt32Bits(ground), callback));
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            public static class CanonicalSessionWindow { public static bool IsOpen = true; }
            public static class CanonicalNativeSeed {
                public static Action observeBeforeStart;
                public static void BeforeStart() => observeBeforeStart?.Invoke();
            }
        }
        public static class Probe {
            static readonly object protocolSession = new();
            static object currentProtocolSession = protocolSession;
            static int cleanupCalls, nativeStarts;
            static KPrefabID oldPrefab;
            static object terminalOldWorld;
            static void Check(bool value, string why) { if (!value) throw new Exception(why); }
            static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);
            static CreatureSimTemperatureTransfer Owner(int id, int callback, bool loaded = true) {
                var prefab = new KPrefabID { InstanceID = id };
                var minion = new MinionIdentity();
                var owner = new CreatureSimTemperatureTransfer();
                owner.parts[typeof(KPrefabID)] = prefab; owner.parts[typeof(MinionIdentity)] = minion;
                minion.parts[typeof(KPrefabID)] = prefab;
                KPrefabIDTracker.Get().entries[id] = prefab;
                Game.Instance.simComponentCallbackManager.entries[callback] = new Game.ComplexCallbackInfo<int> { callbackData = owner };
                if (loaded) LoadedPrefabIdentity.ObserveDeserialized(prefab);
                return owner;
            }
            static void Send(int callback, int thickness) => SimMessages.AddElementChunk(89887, SimHashes.Creature,
                Float(0x41f00000), Float(0x439b12d4), Float(0x3f800000), Float(thickness), Float(unchecked((int)0x80000000)), callback);
            static void Start() { NativeHarmonyBootstrap.CanonicalNativeSeedPrefix(); nativeStarts++; }
            static void LoadingDestroy(string[] actualCalls) {
                foreach (string call in actualCalls) if (call == "OnCleanUp") {
                    cleanupCalls++;
                    NativeLifecyclePatchAdapter.ResetWorldTransientState();
                    currentProtocolSession = null;
                }
            }
            static void SeedOldWorld() {
                terminalOldWorld = Game.Instance;
                NativeHarmonyBootstrap.TerminalWorld.Arm(terminalOldWorld);
                var owner = Owner(119069, 33554717);
                oldPrefab = owner.GetComponent<KPrefabID>();
                Send(33554717, 0x3b9374bc);
                var emitter = new DissolvingElementDiseaseEmitter();
                emitter.parts[typeof(KPrefabID)] = oldPrefab;
                CanonicalDissolvingInputs.Register(emitter);
                CanonicalSpawnClothesRefresh.BeginPump();
                CanonicalSpawnClothesRefresh.Refresh(owner);
                CanonicalComponentLifecycle.Begin();
                // Interrupted lifecycle work is allowed to have a live scope;
                // it cannot retain the old component manager into a new world.
                KComponentCleanUp.SetInCleanUpPhase(true);
            }
            static void RequireRetiredAtSeed() {
                Check(!NativeHarmonyBootstrap.TerminalWorld.Blocks(terminalOldWorld),
                    "terminal latch for the retired world survived native Start");
                CanonicalElementChunkRegistration.Flush();
                Check(SimMessages.sent.Count == 0, "old registration reached the new native Start");
                Check(!LoadedPrefabIdentity.TryGetSavedId(oldPrefab, out _), "old deserialized object retained world ownership");
                int emissions = 0;
                CanonicalDissolvingInputs.Drive(0.02f, emitter => emissions++);
                Check(emissions == 0, "old dissolving emitter remained scheduled");
                CanonicalSpawnClothesRefresh.BeginPump();
                CanonicalSpawnClothesRefresh.Flush();
                CanonicalSpawnClothesRefresh.EndPump();
                Check(CreatureSimTemperatureTransfer.refreshes == 0, "old clothing refresh survived Start");
                Check(!KComponentCleanUp.InCleanUpPhase, "old lifecycle cleanup flag survived Start");
                var components = new KComponents(); KComponentSpawn.instance.comps = components;
                CanonicalComponentLifecycle.Begin(); CanonicalComponentLifecycle.End();
                Check(components.spawns == 1 && components.cleanups == 2, "new lifecycle used a previous component manager");
                Check(ReferenceEquals(protocolSession, currentProtocolSession) && CanonicalSessionWindow.IsOpen,
                    "world retirement terminated the shared protocol session");
            }
            public static void Run(string[] actualDestructionCalls) {
                // Negative control: execute the actual loading destruction
                // callback selection, then omit only the newly added Start hook.
                SeedOldWorld(); LoadingDestroy(actualDestructionCalls);
                Check(cleanupCalls == 0, "negative control did not exercise the skipped-cleanup path");
                Game.Instance = new Game(); Owner(119069, 130);
                bool duplicate = false;
                try { Send(130, 0x3b03126f); } catch (InvalidOperationException) { duplicate = true; }
                Check(duplicate, "negative control failed to reproduce a new object rejected by the old owner");
                CanonicalElementChunkRegistration.Flush();
                Check(SimMessages.sent.Count == 1 && SimMessages.sent[0].Callback == 33554717
                    && SimMessages.sent[0].Thickness == 0x3b9374bc, "negative control failed to reproduce old-world payload leakage");

                // Production Start retires the terminal latch and all five real owner classes.
                SimMessages.sent.Clear();
                CanonicalNativeSeed.observeBeforeStart = RequireRetiredAtSeed;
                Start();
                for (int round = 0; round < 3; round++) {
                    SeedOldWorld(); LoadingDestroy(actualDestructionCalls); Game.Instance = new Game();
                    Start();
                    var fresh = Owner(119069, 130 + round);
                    Check(LoadedPrefabIdentity.TryGetSavedId(fresh.GetComponent<KPrefabID>(), out int id) && id == 119069,
                        "new saved identity was cleared after deserialization");
                    Send(130 + round, 0x3b03126f);
                    CanonicalElementChunkRegistration.Flush();
                    var expected = new SimMessages.Sent(89887, SimHashes.Creature, 0x41f00000, 0x439b12d4,
                        0x3f800000, 0x3b03126f, unchecked((int)0x80000000), 130 + round);
                    Check(SimMessages.sent.SequenceEqual(new[] { expected }), "new-world payload bytes, callback or count changed");
                    SimMessages.sent.Clear();
                }
                // A Start failure does not resurrect retired work, and retry
                // retires objects that a failed attempt managed to create.
                SeedOldWorld(); Game.Instance = new Game();
                CanonicalNativeSeed.observeBeforeStart = () => { RequireRetiredAtSeed(); throw new ApplicationException("start failed"); };
                int before = nativeStarts;
                try { Start(); } catch (ApplicationException) {}
                Check(nativeStarts == before, "failed prefix still entered native Start");
                CanonicalNativeSeed.observeBeforeStart = RequireRetiredAtSeed;
                Start();
                CanonicalSessionWindow.IsOpen = false;
                CanonicalNativeSeed.observeBeforeStart = () => Check(!CanonicalSessionWindow.IsOpen,
                    "world retirement opened the single-player session gate");
                Start();
                Check(ReferenceEquals(protocolSession, currentProtocolSession), "single-player native restart modified protocol state");
            }
        }
        """;
}
