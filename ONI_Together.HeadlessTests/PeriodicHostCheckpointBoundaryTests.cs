using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class PeriodicHostCheckpointBoundaryTests
{
    internal static void Verify()
    {
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/Host/HostAuthorityRecoveryCheckpoint.cs"));
        string method = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(value =>
                value.Identifier.ValueText == "ReadRecoveryCheckpointPoint").ToString();
        string refreshSource = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/Host/HostAuthoritySnapshotRefresh.cs"));
        string refresh = CSharpSyntaxTree.ParseText(refreshSource).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(value =>
                value.Identifier.ValueText == "ReadSnapshotRefreshPoint").ToString();
        var compilation = CSharpCompilation.Create("CheckpointBoundary_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(Fixture.Replace("/* PRODUCTION */", method + "\n" + refresh,
                StringComparison.Ordinal)) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("HostAuthorityCoordinator")!
                .GetMethod("Verify")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        public sealed class Gate { public object SyncRoot = new object(); }
        public sealed class Fence { public bool IsTripped; }
        public sealed class Cut { public bool IsLive = true; public CanonicalSnapshot Published = new CanonicalSnapshot(); }
        public sealed class CanonicalSnapshot { public Manifest Manifest = new Manifest(); }
        public sealed class Manifest { public CommandPrefixAnchor PrefixAnchor = new CommandPrefixAnchor(
            1, 0, 0, 0, new JournalPrefixCommitment()); }
        public sealed class Leases { public List<int> JoiningPeers = new List<int>(); }
        public sealed class Scheduler {
            public List<int> Pending = new List<int>();
            public List<int> CapturePendingCommands() => Pending;
        }
        public sealed class JournalHead { public long LastCommandSequence = 4; }
        public sealed class Journal { public JournalHead Head = new JournalHead(); }
        public sealed class JournalPrefixCommitment {
            public long LastPublishedCommandSequence = 4;
            public long FrameOrdinal = 10;
        }
        public sealed class AppliedSimulationReceipt {
            public long CompletedTick = 300, LastExecutedSequence = 4;
            public int CanonicalGeneration = 1;
            public string StateHash = "verified";
            public JournalPrefixCommitment RequiredJournalCommitment = new JournalPrefixCommitment();
        }
        public static class StateHashCadence {
            public static string Unsealed = "unsealed";
            public static bool ShouldSeal(long tick) => tick % 30 == 0;
        }
        public sealed class CommandPrefixAnchor {
            public long CutTick, CutSequence;
            public JournalPrefixCommitment PrefixCommitment;
            public CommandPrefixAnchor(int generation, long tick, long sequence, long ordinal,
                JournalPrefixCommitment required) {
                CutTick=tick;CutSequence=sequence;PrefixCommitment=required;
            }
        }
        public sealed class HostSnapshotRefreshPoint {
            public HostSnapshotRefreshPoint(CommandPrefixAnchor anchor, string hash) { }
        }
        public sealed class HostAuthorityCoordinator {
            private Gate _gate = new Gate();
            private Fence _terminalFence = new Fence();
            private Cut _cut = new Cut();
            private Leases _leases = new Leases();
            private Scheduler _scheduler = new Scheduler();
            private Journal _journal = new Journal();
            private AppliedSimulationReceipt _hostAppliedReceipt = new AppliedSimulationReceipt();
            private bool _terminal;
            private object _activeTick, _activeTickHandle;
            private void EnsureActive() { }
            /* PRODUCTION */
            public static void Verify() {
                var host = new HostAuthorityCoordinator();
                Require(host.ReadRecoveryCheckpointPoint(300) != null, "completed sealed boundary should be eligible");
                Require(host.ReadSnapshotRefreshPoint() != null, "completed boundary should allow admission refresh");
                host._scheduler.Pending.Add(5);
                host._journal.Head.LastCommandSequence = 5;
                Require(host.ReadRecoveryCheckpointPoint(300) == null,
                    "a newly admitted future command must invalidate an otherwise unchanged old receipt");
                Throws(() => host.ReadSnapshotRefreshPoint());
                host._scheduler.Pending.Clear();
                Require(host.ReadRecoveryCheckpointPoint(300) == null,
                    "journal frontier beyond executed sequence must exclude the checkpoint even with an empty queue");
                Throws(() => host.ReadSnapshotRefreshPoint());
                host._journal.Head.LastCommandSequence = 4;
                host._scheduler.Pending.Add(5);
                Require(host.ReadRecoveryCheckpointPoint(300) == null,
                    "pending queue must exclude checkpoint independently of journal frontier");
                Throws(() => host.ReadSnapshotRefreshPoint());
                host._scheduler.Pending.Clear();
                Require(host.ReadRecoveryCheckpointPoint(300) != null,
                    "checkpoint should be eligible once both future-work conditions are cleared");
                Require(host.ReadSnapshotRefreshPoint() != null, "admission refresh should resume at a clean boundary");
            }
            private static void Throws(Action action) {
                try { action(); } catch (InvalidOperationException) { return; }
                throw new InvalidOperationException("unsafe admission refresh did not reject its pending tail");
            }
            private static void Require(bool condition, string detail) {
                if (!condition) throw new InvalidOperationException(detail);
            }
        }
        """;
}
