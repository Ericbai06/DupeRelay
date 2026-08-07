using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class HostGenesisCompletionMigrationContractTests
{
    internal static int RunCli()
    {
        try
        {
            HostGenesisCompletionMigrationIsFailClosed();
            Console.WriteLine(
                "INFO host genesis contracts implementations=2, duplicate-consume-rejections=2, "
                + "role-shape-checks=3, snapshot-generation-equalities=3");
            Console.WriteLine("PASS host genesis completion migration contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host genesis completion migration contract: " + error);
            return 1;
        }
    }

    private static void HostGenesisCompletionMigrationIsFailClosed()
    {
        InterfaceKeepsCapabilityOutOfCompletionBoundary();
        BootstrapAndCanonicalCompletionsHaveOneShotConsumption();
        RolePredicateIsTheOnlyProductionShapeBoundary();
        SnapshotGenerationIsOwnerAllocatedBeforeFactsCapture();
    }

    private static void InterfaceKeepsCapabilityOutOfCompletionBoundary()
    {
        string source = Source(
            "Multiplayer/Host/Joining/IHostWorldLoadCompletion.cs");
        Require(source, "public interface IHostWorldLoadCompletion");
        Require(source, "WorldLoadLifecycleRole Role { get; }");
        Require(source, "WorldLoadOperationGeneration OperationGeneration { get; }");
        Require(source, "bool IsSameOperationAs(WorldLoadCapability nativeCapability);");
        Require(source, "void ConsumeForGenesis();");
        RequireAbsent(source, "WorldLoadCapability Capability { get; }");
    }

    private static void BootstrapAndCanonicalCompletionsHaveOneShotConsumption()
    {
        var bootstrapLifecycle = new WorldLoadLifecycleStateMachine();
        var bootstrapFence = new HostBootstrapWorldLoadFence(bootstrapLifecycle);
        Require(bootstrapFence.BeginHostBootstrap().Succeeded,
            "Host bootstrap did not begin.");
        Require(bootstrapFence.MarkWorldLoaded(generatedWorld: true).Succeeded,
            "Host bootstrap world load did not mark spawn.");
        Require(bootstrapFence.BeginContinuation().Succeeded,
            "Host bootstrap continuation did not begin.");
        IHostWorldLoadCompletion bootstrap = bootstrapFence.CompleteBootstrap();
        Require(bootstrap.Role == WorldLoadLifecycleRole.HostBootstrap,
            "Bootstrap completion role changed.");
        Require(bootstrap.OperationGeneration.Value > 0,
            "Bootstrap completion has no operation generation.");
        Require(bootstrap.IsSameOperationAs(bootstrapFence.Capability),
            "Bootstrap completion lost capability identity.");
        ConsumeExactlyOnce(bootstrap);

        var canonicalLifecycle = new WorldLoadLifecycleStateMachine();
        var canonicalFence = new HostWorldReloadFence(canonicalLifecycle);
        SnapshotGeneration snapshot = new SnapshotGenerationAllocator().Next();
        Require(canonicalFence.Begin(snapshot).Succeeded,
            "Canonical reload did not begin.");
        Require(canonicalFence.MarkWorldLoaded().Succeeded,
            "Canonical reload world load did not mark spawn.");
        Require(canonicalFence.BeginContinuation().Succeeded,
            "Canonical reload continuation did not begin.");
        Require(!canonicalLifecycle.TryCompleteContinuation(
                canonicalFence.Capability).Succeeded,
            "Canonical reload bypassed its ordered phase chain.");
        Require(canonicalFence.AdvanceToReloadQuorum().Succeeded,
            "Canonical reload quorum phase was skipped.");
        Require(canonicalFence.AdvanceToTailReplay().Succeeded,
            "Canonical reload tail phase was skipped.");
        IHostWorldLoadCompletion canonical =
            canonicalFence.CompleteCanonicalReload();
        Require(canonical.Role == WorldLoadLifecycleRole.HostCanonicalReload,
            "Canonical completion role changed.");
        Require(canonical.OperationGeneration.Value > 0,
            "Canonical completion has no operation generation.");
        Require(canonical.IsSameOperationAs(canonicalFence.Capability),
            "Canonical completion lost capability identity.");
        Require(canonicalFence.Capability.SnapshotGeneration == snapshot,
            "Canonical fence capability changed its snapshot generation.");
        ConsumeExactlyOnce(canonical);
    }

    private static void ConsumeExactlyOnce(IHostWorldLoadCompletion completion)
    {
        completion.ConsumeForGenesis();
        bool rejected = false;
        try
        {
            completion.ConsumeForGenesis();
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Require(rejected, "A completion was consumable more than once.");
    }

    private static void RolePredicateIsTheOnlyProductionShapeBoundary()
    {
        string roles = Source(
            "Multiplayer/Common/Session/HostGenesisOriginRoles.cs");
        Require(roles, "IsHostGenesisOrigin");
        Require(roles, "RequireConsistentNativeShape");
        Require(roles, "WorldLoadLifecycleRole.HostBootstrap");
        Require(roles, "WorldLoadLifecycleRole.HostCanonicalReload");

        HostGenesisOriginRoles.RequireConsistentNativeShape(
            WorldLoadLifecycleRole.HostBootstrap,
            NativeWorldLoadKind.GeneratedWorld,
            hasSnapshotGeneration: false);
        HostGenesisOriginRoles.RequireConsistentNativeShape(
            WorldLoadLifecycleRole.HostCanonicalReload,
            NativeWorldLoadKind.SnapshotArtifact,
            hasSnapshotGeneration: true);
        bool rejected = false;
        try
        {
            HostGenesisOriginRoles.RequireConsistentNativeShape(
                WorldLoadLifecycleRole.HostCanonicalReload,
                NativeWorldLoadKind.GeneratedWorld,
                hasSnapshotGeneration: false);
        }
        catch (ArgumentException)
        {
            rejected = true;
        }
        Require(rejected, "The role predicate accepted an inconsistent native shape.");

        foreach (string relativePath in new[]
                 {
                     "Multiplayer/Host/Genesis/FreshHostGenesisContracts.cs",
                     "Multiplayer/Host/HostAuthorityLifecycleBindingProjection.cs",
                     "Multiplayer/Integration/Runtime/BootstrapWorldLifecycleEventSink.cs"
                 })
        {
            string source = Source(relativePath);
            Require(source, "HostGenesisOriginRoles");
            if (relativePath.Contains("HostAuthorityLifecycleBindingProjection",
                    StringComparison.Ordinal))
                Require(source, "RequireHostGenesisRole");
            else
                Require(source, "IsHostGenesisOrigin");
        }
    }

    private static void SnapshotGenerationIsOwnerAllocatedBeforeFactsCapture()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/FreshHostGenesisOriginFactsSource.cs");
        Require(source, "public sealed class SnapshotGenerationAllocator");
        Require(source, "public SnapshotGeneration Next()");
        Require(source, "internal SnapshotGeneration RequireCurrent()");
        Require(source, "_snapshotGenerations.RequireCurrent()");
        RequireAbsent(source, "_nextSnapshot");
        RequireAbsent(source, "AllocateSnapshot()");

        var allocator = new SnapshotGenerationAllocator();
        SnapshotGeneration first = allocator.Next();
        SnapshotGeneration second = allocator.Next();
        Require(second > first, "Snapshot generation allocator is not monotonic.");
        Require(first.Value == 1 && second.Value == 2,
            "Snapshot generation allocator did not start at one.");

        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs");
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        Require(owner, "SnapshotGenerationAllocator SnapshotGenerations");
        Require(composition, "new SnapshotGenerationAllocator()");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (source is string text && text.Contains(token, StringComparison.Ordinal))
            return;
        throw new InvalidOperationException("Host genesis contract is missing: " + token);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Host genesis contract contains forbidden token: " + token);
    }
}
