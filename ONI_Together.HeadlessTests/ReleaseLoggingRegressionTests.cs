using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class ReleaseLoggingRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS Release logging preserves pacing and faults; Debug diagnostics and counted lazy warnings verified"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        string diagnostics = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together", "Diagnostics");
        string[] sources = new[] { "ProductionLog.cs", "LogRateLimiter.cs", "RuntimeTelemetry.cs" }
            .Select(file => File.ReadAllText(Path.Combine(diagnostics, file))).Append(Probe).ToArray();
        CompileAndRun(sources, debug: false);
        CompileAndRun(sources, debug: true);
    }

    private static void CompileAndRun(string[] sources, bool debug)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest,
            preprocessorSymbols: debug ? new[] { "DEBUG" } : Array.Empty<string>());
        var compilation = CSharpCompilation.Create("ReleaseLogging_" + Guid.NewGuid(),
            sources.Select(source => CSharpSyntaxTree.ParseText(source, parse)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: debug ? OptimizationLevel.Debug : OptimizationLevel.Release));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("logging production-source fixture failed to compile: "
                + string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("LoggingProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException((debug ? "Debug" : "Release") + " logging regression: "
                + error.InnerException.Message, error.InnerException);
        }
    }

    // Only the external PLib sink is stubbed. Both configurations compile and
    // execute the complete current production logging/telemetry source files.
    private const string Probe = """
        using System;
        using System.Collections.Generic;
        using System.Diagnostics;
        using System.Linq;
        using System.Reflection;
        using System.Threading;
        using System.Threading.Tasks;
        using ONI_Together.Diagnostics;
        using PeterHan.PLib.Core;

        namespace PeterHan.PLib.Core
        {
            public static class PUtil
            {
                public static readonly List<string> DebugLines = new List<string>();
                public static readonly List<string> Warnings = new List<string>();
                public static void LogDebug(string text) { lock (DebugLines) DebugLines.Add(text); }
                public static void LogWarning(string text) { lock (Warnings) Warnings.Add(text); }
            }
        }

        public static class LoggingProbe
        {
            private static int _evaluations;
            private static int _formatCalls;
            private static void Require(bool condition, string message)
            { if (!condition) throw new InvalidOperationException(message); }
            private static int CountInt() { _evaluations++; return 12; }
            private static long CountLong() { _evaluations++; return Stopwatch.GetTimestamp(); }
            private static float CountFloat() { _evaluations++; return 0.05f; }
            private static string CountText() { _evaluations++; return "diagnostic-text"; }
            private static string FormatState((string Source, Exception Error) state)
            { _formatCalls++; return state.Source + ": " + state.Error.Message; }

            public static void Run()
            {
                ConditionalCallsDropArgumentEvaluation();
                FramePacingSurvivesRelease();
                LifecycleAndFaultLogsSurviveRelease();
                RepeatedWarningFormattingIsLazyAndResets();
                CounterWindowsAndConcurrency();
            }

            private static void ConditionalCallsDropArgumentEvaluation()
            {
                ProductionLog.Debug(CountText());
                ProductionLog.DebugEverySeconds(CountText(), 30, () => "periodic-diagnostic");
                RuntimeTelemetry.RecordSent(CountInt());
                RuntimeTelemetry.RecordReceived(CountInt());
                RuntimeTelemetry.RecordPhase(RuntimeTelemetry.PhaseStateHash, CountLong());
                RuntimeTelemetry.RecordContributor(CountText(), CountLong());
                RuntimeTelemetry.RecordTick(CountLong());
                RuntimeTelemetry.RecordTick();
                RuntimeTelemetry.NotePlanDelta(CountFloat());
                RuntimeTelemetry.NotePeerLag(CountLong());
                RuntimeTelemetry.RecordGameUpdate(CountLong());
                RuntimeTelemetry.NoteUpdateStart(CountLong());
                RuntimeTelemetry.RecordOurPostfix(CountLong());
        #if DEBUG
                Require(_evaluations == 13, "Debug diagnostics unexpectedly dropped call arguments");
                Require(PUtil.DebugLines.Any(line => line.Contains("diagnostic-text")), "Debug logging was removed");
                RuntimeTelemetry.VerbosePackets = true;
                RuntimeTelemetry.RecordSent(123);
                RuntimeTelemetry.RecordReceived(456);
                Require(PUtil.DebugLines.Any(line => line.Contains("sent 123 bytes"))
                    && PUtil.DebugLines.Any(line => line.Contains("received 456 bytes")), "Debug packet diagnostics missing");
                // Force the diagnostic window to expire without sleeping 30s.
                typeof(RuntimeTelemetry).GetField("_windowStartMs", BindingFlags.Static | BindingFlags.NonPublic)
                    .SetValue(null, -30001L);
                RuntimeTelemetry.RecordTick(17);
                Require(PUtil.DebugLines.Any(line => line.Contains("[telemetry]")), "Debug summary missing");
        #else
                Require(_evaluations == 0, "Release evaluated diagnostic arguments");
                Require(PUtil.DebugLines.Count == 0, "Release emitted diagnostic logs");
                Require(typeof(RuntimeTelemetry).GetMethod("ReportIfWindowElapsed", BindingFlags.Static | BindingFlags.NonPublic) == null,
                    "Release retained summary formatter code");
                Require(typeof(RuntimeTelemetry).GetField("ContributorTicks", BindingFlags.Static | BindingFlags.NonPublic) == null,
                    "Release retained diagnostic contributor dictionary");
                Require(typeof(RuntimeTelemetry).GetField("VerbosePackets") == null,
                    "Release exposed an ineffective verbose-packet setting");
        #endif
            }

            private static void FramePacingSurvivesRelease()
            {
                int before = PUtil.DebugLines.Count;
                var stamp = typeof(RuntimeTelemetry).GetField("_lastFrameStamp", BindingFlags.Static | BindingFlags.NonPublic);
                var average = typeof(RuntimeTelemetry).GetField("_frameAverageMicros", BindingFlags.Static | BindingFlags.NonPublic);
                average.SetValue(null, 10000L);
                stamp.SetValue(null, Stopwatch.GetTimestamp() - Stopwatch.Frequency / 20);
                RuntimeTelemetry.RecordFrame();
                long first = RuntimeTelemetry.ReadAverageFrameMicroseconds();
                Require(first >= 25000, "frame pacing stopped updating its rolling average");
                stamp.SetValue(null, Stopwatch.GetTimestamp() - Stopwatch.Frequency / 1000);
                RuntimeTelemetry.RecordFrame();
                Require(RuntimeTelemetry.ReadAverageFrameMicroseconds() < first,
                    "frame pacing average no longer responds to faster frames");
        #if !DEBUG
                Require(PUtil.DebugLines.Count == before, "Release frame sampling emitted a performance summary");
        #endif
            }

            private static void LifecycleAndFaultLogsSurviveRelease()
            {
                ProductionLog.NoteRole("host");
                ProductionLog.NoteTick(42);
                ProductionLog.Log("session started");
                ProductionLog.LogWarning("peer rejected");
                ProductionLog.LogError("session fault");
                Require(PUtil.DebugLines.Last().Contains("[host t42] session started"), "critical lifecycle log lost its stamp");
                Require(PUtil.Warnings.Any(line => line.Contains("peer rejected")), "warning removed");
                Require(PUtil.Warnings.Any(line => line.Contains("[ERROR] session fault")), "fault did not use safe warning sink");
            }

            private static void RepeatedWarningFormattingIsLazyAndResets()
            {
                ProductionLog.ForgetRoleAndTick();
                int before = PUtil.Warnings.Count;
                (string Source, Exception Error) state = ("transport", new InvalidOperationException("native failure"));
                Func<(string Source, Exception Error), string> format = FormatState;
                ProductionLog.WarnEverySeconds("transport.failure", 100000, state, format);
                Require(_formatCalls == 1 && PUtil.Warnings.Count == before + 1, "first warning was suppressed");
                Require(PUtil.Warnings.Last().Contains("occurrences=1 suppressed=0"), "first warning count missing");
                long allocation = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) ProductionLog.WarnEverySeconds("transport.failure", 100000, state, format);
                allocation = GC.GetAllocatedBytesForCurrentThread() - allocation;
                Require(_formatCalls == 1 && PUtil.Warnings.Count == before + 1,
                    "suppressed warnings evaluated formatter or emitted output");
                Require(allocation <= 1024, "suppressed warning path allocated per attempt");
                ProductionLog.WarnEverySeconds("transport.other", 100000, state, format);
                Require(_formatCalls == 2, "different stable warning keys interfered");
                ProductionLog.ForgetRoleAndTick();
                ProductionLog.WarnEverySeconds("transport.failure", 100000, state, format);
                Require(_formatCalls == 3 && PUtil.Warnings.Last().Contains("[?]")
                    && PUtil.Warnings.Last().Contains("occurrences=1 suppressed=0"),
                    "session reset did not reset warning counters/window/stamp");
                ProductionLog.WarnEverySeconds("legacy", 100000, () => { _formatCalls++; return "legacy warning"; });
                ProductionLog.WarnEverySeconds("legacy", 100000, () => { throw new InvalidOperationException("must stay lazy"); });
                Require(_formatCalls == 4, "legacy lazy warning API changed behavior");
            }

            private static void CounterWindowsAndConcurrency()
            {
                long now = 0;
                var limiter = new LogRateLimiter(() => Interlocked.Read(ref now));
                Require(limiter.TryTake("warning", 1, out long total, out long suppressed)
                    && total == 1 && suppressed == 0, "first counter window missing");
                for (int i = 0; i < 3; i++) Require(!limiter.TryTake("warning", 1, out _, out _), "warning window did not suppress");
                now = 999;
                Require(!limiter.TryTake("warning", 1, out _, out _), "warning deadline fired early");
                now = 1000;
                Require(limiter.TryTake("warning", 1, out total, out suppressed)
                    && total == 6 && suppressed == 4, "cumulative/suppressed counts were lost");
                now = 2000;
                Require(limiter.TryTake("warning", 1, out total, out suppressed)
                    && total == 7 && suppressed == 0, "suppressed count did not reset after output");
                limiter.Clear();
                Require(limiter.TryTake("warning", 1, out total, out suppressed)
                    && total == 1 && suppressed == 0, "counter reset failed");
                limiter.Clear();
                int emissions = 0;
                Parallel.For(0, 10000, index => { if (limiter.TryTake("parallel", 1, out _, out _)) Interlocked.Increment(ref emissions); });
                Require(emissions == 1, "concurrent warning calls emitted more than one line");
                now = 3000;
                Require(limiter.TryTake("parallel", 1, out total, out suppressed)
                    && total == 10001 && suppressed == 9999, "concurrent attempts lost cumulative counts");
                foreach (double invalid in new[] { 0, -1, double.NaN, double.PositiveInfinity })
                    Require(!limiter.TryTake("invalid", invalid, out _, out _), "invalid warning interval accepted");
                Require(!limiter.TryTake(null, 1, out _, out _), "null key crashed or entered limiter");
            }
        }
        """;
}
