using System.Collections;
using System.Reflection;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Phase 2 produced the first real in-game signal: Harmony install threw
/// <c>BadImageFormatException: Method has no body</c> on
/// <c>world.incubation.go-to</c>. <c>StateMachine.Instance.GoTo</c> carries an
/// abstract overload (token 0x060092f1, rva 0) next to a concrete one
/// (token 0x060092fb), and the catalog resolved the abstract declaration.
///
/// The ABI manifest reported 116/116 exact resolves, so the resolve count was a
/// false green for the ingress subset: reflection resolves abstract, interface and
/// internal-call declarations exactly as readily as ordinary methods, while Harmony
/// needs IL to rewrite.
///
/// A game restart only ever reveals the first offending target. This sweep reports
/// every unpatchable target in one offline pass, so the class can be closed in a
/// single batch rather than one restart per error.
/// </summary>
internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private static void EveryNativeTargetCanCarryAHarmonyPatch()
    {
        EnsureRealGameAssembliesLoaded();
        Type catalogType = ProductionType(
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyTargetCatalog");
        object catalog = InvokeStatic(catalogType, "Create")
            ?? throw new InvalidOperationException("Native target catalog was not created");
        var targets = (IDictionary)Read(
            Read(catalog, "AbiManifest")
                ?? throw new InvalidOperationException(
                    "Native ABI manifest was not resolved"),
            "Targets")!;

        var unpatchable = new List<string>();
        foreach (DictionaryEntry entry in targets)
        {
            object fact = entry.Value!;
            if ((bool)Read(fact, "IsPatchable")!) continue;
            unpatchable.Add(
                $"{entry.Key} [{Read(fact, "UnpatchableReason")}] "
                + Describe((MethodInfo)Read(fact, "Method")!));
        }
        unpatchable.Sort(StringComparer.Ordinal);

        Console.WriteLine(
            $"Native_PATCHABILITY inspected={targets.Count} "
            + $"unpatchable={unpatchable.Count}");
        foreach (string violation in unpatchable)
            Console.WriteLine("Native_UNPATCHABLE " + violation);

        Require(
            unpatchable.Count == 0,
            $"{unpatchable.Count} Native target(s) cannot carry a Harmony patch: "
            + string.Join("; ", unpatchable));
    }

    private static string Describe(MethodInfo method)
        => $"{method.DeclaringType?.FullName}.{method.Name}("
            + string.Join(
                ", ", method.GetParameters().Select(p => p.ParameterType.Name))
            + $") -> {method.ReturnType.Name}"
            + $"token=0x{method.MetadataToken:x8}"
            + $"declaringAssembly={method.DeclaringType?.Assembly.GetName().Name}";
}
