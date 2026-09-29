using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalComponentLifecycleRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical lifecycle: frame-end unregister precedes native destruction, gravity retains every survivor, failure/reset clears phase");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical lifecycle: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string source = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalComponentLifecycle.cs");
        VerifySource(File.ReadAllText(source));
    }

    private static void VerifySource(string source)
    {
        // Compile the actual lifecycle controller. The stand-ins preserve the
        // native deferred-removal/compacted-array behavior and make access to a
        // destroyed building explicit, without depending on a Unity process.
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            namespace UnityEngine { public static class Time { public static float deltaTime => .013f; } }
            public class KComponents {
                public class Item { public int id, steps; public bool land, destroyed; }
                public List<Item> data = new(), cleanup = new();
                public List<string> events = new();
                public int renders, spawns;
                public bool failCleanup;
                public void Spawn() { spawns++; }
                public void RenderEveryTick(float dt) { renders++; }
                public void CleanUp() {
                    if (failCleanup) throw new ApplicationException("cleanup failed");
                    foreach (var item in cleanup.ToArray()) Free(item);
                    cleanup.Clear();
                }
                public void Free(Item item) {
                    int i = data.IndexOf(item);
                    if (i < 0) return;
                    // StructureTemperatureComponents.SimUnregister reads the
                    // building's transform here. Unity has invalidated it once
                    // the frame-end OnDestroy callback has returned.
                    if (item.destroyed)
                        throw new NullReferenceException("SimUnregister read building.transform after native destruction");
                    events.Add("unregister:" + item.id);
                    data[i] = data[data.Count - 1];
                    data.RemoveAt(data.Count - 1);
                }
                public void Remove(Item item) {
                    if (KComponentCleanUp.InCleanUpPhase) Free(item);
                    else cleanup.Add(item);
                }
                public void DestroyNative(Item item) {
                    events.Add("destroy:" + item.id);
                    item.destroyed = true;
                }
                public void Gravity() {
                    for (int i = 0; i < data.Count; i++) {
                        var item = data[i];
                        if (cleanup.Contains(item)) continue;
                        item.steps++;
                        if (item.land) Remove(item);
                    }
                }
            }
            public class KComponentSpawn {
                public static KComponentSpawn instance = new();
                public KComponents comps = new();
                public void Update() {
                    if (!CanonicalComponentLifecycle.SpawnUpdatePrefix(this)) return;
                    KComponentCleanUp.SetInCleanUpPhase(false);
                    comps.Spawn();
                    comps.RenderEveryTick(UnityEngine.Time.deltaTime);
                }
                public void FixedUpdate() {
                    if (!CanonicalComponentLifecycle.AllowOriginalLifecycle()) return;
                    KComponentCleanUp.SetInCleanUpPhase(false);
                    comps.Spawn();
                }
            }
            public class KComponentCleanUp {
                public static bool InCleanUpPhase;
                public static void SetInCleanUpPhase(bool value) => InCleanUpPhase = value;
                public void Update() {
                    if (!CanonicalComponentLifecycle.AllowOriginalLifecycle()) return;
                    SetInCleanUpPhase(true);
                    KComponentSpawn.instance.comps.CleanUp();
                }
                public void FixedUpdate() {
                    if (CanonicalComponentLifecycle.AllowOriginalLifecycle()) SetInCleanUpPhase(true);
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow { public static bool IsOpen; }
                public static class CanonicalSubStepWindow {
                    public static bool IsDriving;
                    public static void Open() => IsDriving = true;
                    public static void Close() => IsDriving = false;
                }
                public static class Probe {
                    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
                    static KComponents Make() {
                        var c = new KComponents();
                        c.data.Add(new() { id = 1, land = true });
                        c.data.Add(new() { id = 2 });
                        KComponentSpawn.instance.comps = c;
                        return c;
                    }
                    static int Original(bool immediate) {
                        var c = Make();
                        var survivor = c.data[1];
                        KComponentCleanUp.SetInCleanUpPhase(immediate);
                        c.Gravity();
                        return survivor.steps;
                    }
                    static void RenderFrames(int frames, bool cleanupLast) {
                        var cleanup = new KComponentCleanUp();
                        for (int f = 0; f < frames; f++) {
                            cleanup.FixedUpdate();
                            KComponentSpawn.instance.FixedUpdate();
                            if (cleanupLast) { KComponentSpawn.instance.Update(); cleanup.Update(); }
                            else { cleanup.Update(); KComponentSpawn.instance.Update(); }
                        }
                    }
                    static void FrameEndDestruction(int frames, bool cleanupLast) {
                        CanonicalComponentLifecycle.ResetWorld();
                        CanonicalSessionWindow.IsOpen = true;
                        var c = Make();
                        var building = c.data[0];
                        CanonicalComponentLifecycle.Begin();
                        CanonicalComponentLifecycle.End();
                        RenderFrames(frames, cleanupLast);
                        // Unity invokes BuildingComplete.OnCleanUp between
                        // canonical ticks, then invalidates the native object.
                        c.Remove(building);
                        c.DestroyNative(building);
                        // The old End reset the cleanup phase: Remove merely
                        // queued the building, and this Begin then reads its
                        // dead transform. Keep this call before phase asserts
                        // so the negative control reproduces the actual fault.
                        CanonicalComponentLifecycle.Begin();
                        Check(c.events.SequenceEqual(new[] { "unregister:1", "destroy:1" }),
                            "building unregistration did not precede native destruction");
                        Check(!KComponentCleanUp.InCleanUpPhase && !CanonicalSubStepWindow.IsDriving,
                            "next simulation began in immediate cleanup phase");
                        Check(c.data.Count == 1 && c.data[0].id == 2 && c.cleanup.Count == 0,
                            "destroyed building survived in the component table");
                        Check(c.renders == frames && c.spawns == 2,
                            "frame-end destruction changed the presentation or spawn pump");
                        CanonicalComponentLifecycle.End();
                        Check(KComponentCleanUp.InCleanUpPhase && !CanonicalSubStepWindow.IsDriving,
                            "successful End did not retain the native frame-end cleanup phase");
                    }
                    static int Canonical(int frames, bool cleanupLast) {
                        CanonicalComponentLifecycle.ResetWorld();
                        CanonicalSessionWindow.IsOpen = true;
                        var c = Make();
                        var survivor = c.data[1];
                        for (int tick = 0; tick < 12; tick++) {
                            RenderFrames(frames, cleanupLast);
                            CanonicalComponentLifecycle.Begin();
                            Check(!KComponentCleanUp.InCleanUpPhase, "simulation entered immediate cleanup phase");
                            c.Gravity();
                            CanonicalComponentLifecycle.End();
                            Check(KComponentCleanUp.InCleanUpPhase && !CanonicalSubStepWindow.IsDriving,
                                "successful End lost its cleanup phase or leaked the driving scope");
                        }
                        Check(c.renders == 12 * frames, "presentation pump was lost or duplicated");
                        Check(c.spawns == 12 && c.data.Count == 1 && c.cleanup.Count == 0,
                            "component lifecycle still depends on frames");
                        return survivor.steps;
                    }
                    static void CheckClosed(string operation) {
                        Check(!CanonicalSubStepWindow.IsDriving && !KComponentCleanUp.InCleanUpPhase,
                            operation + " retained cleanup phase or driving scope");
                    }
                    public static void Run() {
                        CanonicalSessionWindow.IsOpen = false;
                        Check(Original(true) == 0 && Original(false) == 1,
                            "negative control did not reproduce compacted-array skip");
                        foreach (int frames in new[] { 0, 1, 9 })
                            foreach (bool last in new[] { false, true }) FrameEndDestruction(frames, last);
                        foreach (int frames in new[] { 0, 1, 9 })
                            foreach (bool last in new[] { false, true })
                                Check(Canonical(frames, last) == 12, "canonical gravity skipped a survivor");
                        var c = Make();
                        c.failCleanup = true;
                        bool failed = false;
                        try { CanonicalComponentLifecycle.Begin(); }
                        catch (ApplicationException) { failed = true; }
                        Check(failed, "begin did not surface cleanup failure");
                        CheckClosed("begin failure");
                        c.failCleanup = false;
                        CanonicalComponentLifecycle.Begin();
                        c.failCleanup = true;
                        failed = false;
                        try { CanonicalComponentLifecycle.End(); }
                        catch (ApplicationException) { failed = true; }
                        Check(failed, "end did not surface cleanup failure");
                        CheckClosed("end failure");
                        c.failCleanup = false;
                        CanonicalComponentLifecycle.Begin();
                        CanonicalComponentLifecycle.Abort();
                        CheckClosed("explicit abort");
                        CanonicalComponentLifecycle.Begin();
                        CanonicalComponentLifecycle.End();
                        CanonicalComponentLifecycle.ResetWorld();
                        CheckClosed("world reset after successful End");
                        CanonicalComponentLifecycle.Begin();
                        CanonicalComponentLifecycle.ResetWorld();
                        CheckClosed("world reset during an open lifecycle");
                        CanonicalSessionWindow.IsOpen = false;
                        int before = c.spawns;
                        KComponentSpawn.instance.Update();
                        Check(c.spawns == before + 1, "single-player spawn pump changed");
                        new KComponentCleanUp().Update();
                        Check(KComponentCleanUp.InCleanUpPhase, "single-player cleanup stopped retaining its native phase");
                        CanonicalComponentLifecycle.ResetWorld();
                        CheckClosed("final world reset");
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ComponentLifecycle_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
