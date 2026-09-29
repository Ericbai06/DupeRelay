using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalOrderedDueQueueRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical ordered due queue and unstable dig integration");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical ordered due queue: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string queuePath = Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalOrderedDueQueue.cs");
        string source = File.ReadAllText(queuePath);
        var compilation = CSharpCompilation.Create("CanonicalDueQueue_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Fixture) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "production due queue failed to compile: "
            + string.Join("; ", result.Diagnostics));
        Assembly probeAssembly = Assembly.Load(bytes.ToArray());
        probeAssembly.GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
        VerifyIntegration(root);
    }

    private static void VerifyIntegration(string root)
    {
        string catalog = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        string bootstrap = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        string substep = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"));
        string dispatcher = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalUnstableDigRecheck.cs"));
        Require(catalog.Contains("diggable.periodic-unstable-recheck", StringComparison.Ordinal)
            && catalog.Contains("PeriodicUnstableFallingRecheck", StringComparison.Ordinal),
            "the vanilla unstable-dig coroutine is absent from the exact ABI target catalog");
        Require(bootstrap.Contains("catalog.Get(\"diggable.periodic-unstable-recheck\")",
                StringComparison.Ordinal)
            && bootstrap.Contains("CanonicalUnstableDigRecheck.PeriodicRecheckPrefix",
                StringComparison.Ordinal),
            "the render-clocked coroutine is not replaced at the cataloged seam");
        Require(substep.Contains("CanonicalUnstableDigRecheck.Drive()", StringComparison.Ordinal)
            && dispatcher.Contains("CanonicalWallClock.Now", StringComparison.Ordinal)
            && dispatcher.Contains("CanonicalSubStepWindow.IsDriving", StringComparison.Ordinal)
            && dispatcher.Contains("OnSolidChanged", StringComparison.Ordinal),
            "the due callback is not dispatched from the canonical clock and sub-step");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string Fixture = """
        using System;
        using System.Linq;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        public sealed class Item { public int Id; }
        public static class Probe {
            private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
            private static void Throws<T>(Action action, string message) where T:Exception {
                try { action(); } catch (T) { return; }
                throw new Exception(message);
            }
            public static void Run() {
                var q = new CanonicalOrderedDueQueue<Item>();
                var twenty = new Item { Id=20 }; var ten = new Item { Id=10 }; var thirty = new Item { Id=30 };
                q.Schedule(20, twenty, 5f); q.Schedule(30, thirty, 5f); q.Schedule(10, ten, 5f);
                Check(q.TakeDue(4.999f, 2f).Count==0, "queue fired before its deadline");
                Check(q.Count==3, "early poll discarded queued callbacks");
                var first = q.TakeDue(5f, 2f).Select(entry=>entry.StableId).ToArray();
                Check(first.SequenceEqual(new[]{10,20,30}), "due callbacks were not ordered by stable identity");
                Check(q.Count==0, "due callbacks remained pending after removal");

                q.Schedule(7, ten, 8f); q.Schedule(7, ten, 6f); q.Schedule(7, ten, 9f);
                Check(q.TakeDue(5.999f, 2f).Count==0, "earlier duplicate deadline fired too soon");
                Check(q.TakeDue(6f, 2f).Count==1, "duplicate request postponed or lost its earliest deadline");

                q.Schedule(8, twenty, float.NegativeInfinity);
                Check(q.TakeDue(float.NegativeInfinity, 2f).Count==0,
                    "unavailable canonical clock consumed an unarmed delay");
                Check(q.TakeDue(10f, 2f).Count==0, "unarmed timer fired while it was being armed");
                Check(q.TakeDue(11.999f, 2f).Count==0, "unarmed timer did not wait the full canonical delay");
                var armed = q.TakeDue(12f, 2f);
                Check(armed.Count==1 && armed[0].StableId==8,
                    "unarmed timer was not re-armed from the first canonical clock read");

                q.Schedule(9, ten, 3f);
                Throws<InvalidOperationException>(()=>q.Schedule(9, thirty, 2f),
                    "duplicate stable identity for a different object was accepted");
                Check(q.Remove(9) && !q.Remove(9), "explicit removal did not preserve queue identity");
                q.Schedule(11, thirty, 3f); q.Clear();
                Check(q.Count==0 && q.TakeDue(10f, 2f).Count==0, "clear retained stale callbacks");
            }
        }
        """;
}
