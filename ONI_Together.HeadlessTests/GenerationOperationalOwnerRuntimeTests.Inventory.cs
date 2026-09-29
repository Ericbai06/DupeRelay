using System.Collections;
using System.Reflection;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private const string PhysicsInfrastructureId = "game.unsafe-sim-200ms";

    private static void VerifyRequiredPhysicsInventory(Assembly production, object targets)
    {
        Type manifest = production.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Abi.NativeGameAbiManifest", true)!;
        MethodInfo validate = manifest.GetMethod("ValidateInventory",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        IDictionary original = CopyInventory(targets);
        validate.Invoke(null, [original]);

        IDictionary missing = CopyInventory(targets);
        missing.Remove(PhysicsInfrastructureId);
        RequireInventoryRejected(validate, missing, "inventory mismatch");

        IDictionary renamed = CopyInventory(targets);
        object physics = renamed[PhysicsInfrastructureId]!;
        renamed.Remove(PhysicsInfrastructureId);
        renamed.Add("game.unexpected-physics", physics);
        RequireInventoryRejected(validate, renamed, "UnsafeSim200ms");

        IDictionary misclassified = CopyInventory(targets);
        object protocolKey = misclassified.Keys.Cast<object>().First(key =>
            ReadIsolated(misclassified[key]!, "Inventory")!.ToString() == "ProtocolSurface");
        misclassified[PhysicsInfrastructureId] = misclassified[protocolKey];
        misclassified[protocolKey] = physics;
        RequireInventoryRejected(validate, misclassified, "UnsafeSim200ms");
        IDictionary missingEmote = CopyInventory(targets);
        object emote = missingEmote["critter-emote.cooldown-delay"]!;
        missingEmote.Remove("critter-emote.cooldown-delay");
        missingEmote.Add("critter-emote.unexpected-delay", emote);
        RequireInventoryRejected(validate, missingEmote, "emote cooldown callback");
        IDictionary missingCellChanges = CopyInventory(targets);
        object cellChanges = missingCellChanges["cell-change.update"]!;
        missingCellChanges.Remove("cell-change.update");
        missingCellChanges.Add("cell-change.unexpected", cellChanges);
        RequireInventoryRejected(validate, missingCellChanges, "cell-change callback pump");
        Console.WriteLine("PASS real ABI inventory rejects missing, renamed and misclassified physics boundary");
    }

    private static IDictionary CopyInventory(object targets)
    {
        Type[] arguments = targets.GetType().GetGenericArguments();
        var copy = (IDictionary)Activator.CreateInstance(
            typeof(Dictionary<,>).MakeGenericType(arguments))!;
        foreach (object entry in (IEnumerable)targets)
            copy.Add(ReadIsolated(entry, "Key")!, ReadIsolated(entry, "Value"));
        return copy;
    }

    private static void RequireInventoryRejected(MethodInfo validate, IDictionary targets, string reason)
    {
        try { validate.Invoke(null, [targets]); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException failure)
        {
            Require(failure.Message.Contains(reason, StringComparison.OrdinalIgnoreCase),
                "inventory rejected for the wrong reason: " + failure.Message);
            return;
        }
        throw new InvalidOperationException("ABI inventory accepted invalid physics boundary");
    }
}
