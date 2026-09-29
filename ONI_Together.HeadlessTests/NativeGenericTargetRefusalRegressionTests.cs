using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.Native.Abi;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// A generic method is as unpatchable under Mono as a generic declaring type,
/// and this refuses one offline rather than on a rig.
/// </summary>
/// <remarks>
/// <c>SimAndRenderScheduler.Schedule&lt;T&gt;</c> was patched for all five sim
/// interfaces through <c>MakeGenericMethod</c>, on the reasoning that `this` is
/// <c>SimAndRenderScheduler</c> in every instantiation, so no emitted wrapper
/// could declare a receiver another instantiation would fail to cast to. The
/// receiver was never the problem: Mono shares one native code body across all
/// reference-type instantiations of a generic method, so every instantiation
/// entered whichever body carried the patch, with arguments bound at the wrong
/// types. The live two-machine rig logged
/// <c>'ConversationManager SIM_200ms' updater 'Game' has no usable
/// KPrefabID.InstanceID</c> -- a bucket name and an updater that cannot belong
/// together, because <c>UpdaterManager&lt;T&gt;.Add</c> derives the name from
/// <c>updater.GetType()</c> -- and then
/// <c>System.InvalidCastException: Specified cast is not valid</c> out of
/// <c>KMonoBehaviour.Spawn</c> at IL offset 0x0005d, which is the
/// <c>SimAndRenderScheduler.instance.Add</c> call. <c>Game.OnSpawn</c> aborted,
/// the world spawn never completed, and the host sat in HostLoading emitting
/// <c>[pre-generation] tick N ignored in state Unarmed</c> forever.
///
/// So this pins two things. The classification, so
/// <c>EveryNativeTargetCanCarryAHarmonyPatch</c> refuses a generic target the
/// moment one is registered; and the catalog's inability to express one at all,
/// because a catalog that can name a generic instantiation invites the same
/// attempt back.
/// </remarks>
internal static class NativeGenericTargetRefusalRegressionTests
{
    private const string NativeRoot = "ONI_Together/Multiplayer/GameBridge/Native";

    internal static void VerifyAll()
    {
        GenericMethodsAreClassifiedUnpatchable();
        TheCatalogCannotExpressAGenericTarget();
    }

    private static void GenericMethodsAreClassifiedUnpatchable()
    {
        MethodInfo classify = typeof(NativeAbiTargetFact).GetMethod(
                "ResolveUnpatchableReason",
                BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(
                typeof(NativeAbiTargetFact).FullName, "ResolveUnpatchableReason");

        MethodInfo definition = typeof(SchedulerShape).GetMethod(
            nameof(SchedulerShape.Schedule))!;
        Require((string?)classify.Invoke(null, [definition]) == "open-generic",
            "an open generic definition is no longer refused");
        // The exact shape that reached the rig: a non-generic declaring type,
        // a constructed generic method over a reference type argument.
        MethodInfo constructed = definition.MakeGenericMethod(typeof(SimUpdater));
        Require(constructed.DeclaringType is { IsGenericType: false },
            "the pinned shape must have a non-generic declaring type");
        Require(!constructed.ContainsGenericParameters,
            "the pinned shape must be a constructed generic method");
        Require((string?)classify.Invoke(null, [constructed])
                == "generic-method-shares-native-code",
            "a constructed generic method is not refused, so the Schedule<T> "
            + "patch could be installed again and would fail on a rig");
        // Not over-refusing: an ordinary method on the same type still passes,
        // otherwise the refusal would be indistinguishable from a broken check.
        Require((string?)classify.Invoke(
                null, [typeof(SchedulerShape).GetMethod(nameof(SchedulerShape.Tick))!])
                == null,
            "an ordinary method is now refused as well");

        // The classification only fails closed if the fact reads it, and the
        // patchability sweep reads the fact.
        Require(Source("Abi/NativeAbiTargetFact.cs").Contains(
                "UnpatchableReason = ResolveUnpatchableReason(Method);",
                StringComparison.Ordinal),
            "the target fact no longer takes its reason from the classifier");
    }

    private static void TheCatalogCannotExpressAGenericTarget()
    {
        string signature = Source("Harmony/NativeMethodSignature.cs");
        Require(signature.Contains("method.ContainsGenericParameters", StringComparison.Ordinal),
            "signature matching no longer rejects a method carrying type parameters");
        foreach (string forbidden in new[] { "ClosedOver", "GenericArgument" })
            Require(!signature.Contains(forbidden, StringComparison.Ordinal),
                "a native target can state a generic argument again: " + forbidden);
        foreach (string file in new[]
                 {
                     "Harmony/NativeMethodSignature.cs",
                     "Harmony/NativeHarmonyTargetCatalog.Abi.cs",
                     "Harmony/NativeHarmonyBootstrap.cs",
                     "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"
                 })
            Require(!Source(file).Contains("MakeGenericMethod", StringComparison.Ordinal),
                "a generic method is being constructed for a Harmony target again: "
                + file);
    }

    private sealed class SimUpdater { }

    private sealed class SchedulerShape
    {
        public string Schedule<TSimUpdateType>(string name, TSimUpdateType updater)
            => name + updater;

        public void Tick() { }
    }

    private static string Source(string relative)
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), NativeRoot, relative));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
