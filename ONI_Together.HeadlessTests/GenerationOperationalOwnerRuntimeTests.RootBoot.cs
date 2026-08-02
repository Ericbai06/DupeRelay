using System.Collections;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Exercises the real production boot graph end to end against the installed U59
/// assemblies: pre-root composition, durable owner preparation, the single
/// generation provider composition seam, and persistent root construction.
///
/// This replaces source-text assertions about the boot order. Those assert that
/// certain characters appear in certain files; this asserts that the graph the
/// game will actually construct does construct, closes all 11 provider ids, binds
/// exactly once, and fails closed on a second bind.
/// </summary>
internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private const string RuntimeNamespace =
        "ONI_Together.Multiplayer.Integration.Runtime.";

    private static void ProductionRootBootConstructsOffline()
    {
        BootGraph boot = ComposeRealBootGraph();

        Require(
            (bool)Read(boot.GenerationSlots, "HasOperationalAssembly")!,
            "production boot did not bind an operational generation assembly");

        var required = (IEnumerable)Read(
            boot.GenerationSlots, "RequiredOperationalProviderIds")!;
        var missing = (IEnumerable)Read(
            boot.GenerationSlots, "MissingOperationalProviderIds")!;
        Require(
            Count(required) == 11,
            $"production boot must close 11 provider ids, saw {Count(required)}");
        Require(
            Count(missing) == 0,
            "production boot left generation providers unbound: "
            + string.Join(", ", missing.Cast<object>()));

        Require(
            InvokeStatic(
                ProductionType(RuntimeNamespace + "ProductionPersistentRootComposition"),
                "Compose", boot.PreRoot, boot.Owners) is MultiplayerPersistentRoot,
            "production boot did not produce a persistent root");
    }

    private static void ProductionRootBootRejectsSecondAssemblyBind()
    {
        BootGraph boot = ComposeRealBootGraph();

        Throws<InvalidOperationException>(
            () => InvokeStatic(
                ProductionType(RuntimeNamespace + "ProductionGenerationProviderComposition"),
                "Compose", boot.PreRoot, boot.Owners),
            "a second generation provider composition on the same pre-root");
    }

    /// <summary>
    /// The construction-proven gate replaced a pre-gate that could never be
    /// satisfied. It is only a stronger gate if every provider id still terminates
    /// the boot with its own typed blocker, so prove the translation is total over
    /// the root blocker set and closed against anything else.
    /// </summary>
    private static void AbsentProviderStillTerminatesBootWithTypedBlocker()
    {
        Type ids = ProductionType(
            RuntimeNamespace + "ProductionGenerationAssemblyProviderIds");
        Type rootComposition = ProductionType(
            RuntimeNamespace + "ProductionGenerationRootComposition");
        var rootBlockers = (IEnumerable)(ids
            .GetProperty(
                "RootBlockers",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?.GetValue(null)
            ?? throw new InvalidOperationException(
                "root blocker provider ids are unavailable"));

        int checkedIds = 0;
        foreach (object value in rootBlockers)
        {
            var providerId = (string)value;
            object result = InvokeStatic(
                rootComposition, "FromAbsentProvider", providerId)!;
            Require(
                !(bool)Read(result, "CanBindAtomically")!,
                providerId + " did not terminate the boot when its owner is absent");
            var blockers = (IEnumerable)Read(result, "Blockers")!;
            object blocker = blockers.Cast<object>().Single();
            Require(
                (string)Read(blocker, "ProviderId")! == providerId,
                providerId + " reported another provider id");
            Require(
                !string.IsNullOrWhiteSpace((string)Read(blocker, "DetailId")!),
                providerId + " reported no typed detail id");
            checkedIds++;
        }
        Require(checkedIds == 8, $"expected 8 root blocker ids, saw {checkedIds}");

        Throws<TargetInvocationException>(
            () => rootComposition
                .GetMethod("FromAbsentProvider",
                    BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object?[] { "generation.not-a-provider" }),
            "an unmapped provider id");
    }

    /// <summary>
    /// Builds a fresh pre-root and drives the exact production composition order
    /// from <c>ProductionProcessTopology.ProcessCompositionGraph.Compose</c>.
    /// The slots are per-pre-root instances, so each call is independent.
    /// </summary>
    private static BootGraph ComposeRealBootGraph()
    {
        EnsureRealGameAssembliesLoaded();
        object harmony = Construct(
            LoadRealGameAssembly("0Harmony.dll")
                .GetType("HarmonyLib.Harmony", true)!,
            "oni-together.production-root-boot." + Guid.NewGuid().ToString("n"));
        object preRoot = InvokeStatic(
            ProductionType(RuntimeNamespace + "ProductionPreRootComposition"),
            "Compose",
            harmony,
            ProductionBuildFacts.Capture(Array.Empty<string>()))!;
        object owners = InvokeStatic(
            ProductionType(RuntimeNamespace + "ProductionPersistentRootComposition"),
            "PrepareOwners",
            preRoot,
            new MultiplayerDurableStorageRoot(
                Path.Combine(
                    Path.GetTempPath(),
                    "oni-together-headless-durable",
                    Guid.NewGuid().ToString("n"))))!;
        InvokeStatic(
            ProductionType(RuntimeNamespace + "ProductionGenerationProviderComposition"),
            "Compose", preRoot, owners);
        return new BootGraph(preRoot, owners, Read(preRoot, "Generation")!);
    }

    private static int Count(IEnumerable values)
    {
        int count = 0;
        foreach (object _ in values) count++;
        return count;
    }

    private sealed record BootGraph(
        object PreRoot,
        object Owners,
        object GenerationSlots);
}
