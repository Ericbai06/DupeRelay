using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeFabricatorProposalIngress
    {
        private static readonly WorldProposalCodec<BuildingConfigurationProposal> Codec = new();

        internal static void Validate(MethodBase target, IEnumerable<CodeInstruction> instructions)
        {
            if (target is not MethodInfo method || target.DeclaringType != typeof(ComplexFabricator)
                || !target.IsPublic || target.IsStatic || target.IsGenericMethod || method.ReturnType != typeof(void))
                throw new InvalidOperationException("Native fabricator player queue entry changed.");
            Type[] expected = target.Name switch
            {
                nameof(ComplexFabricator.SetRecipeQueueCount) => new[] { typeof(ComplexRecipe), typeof(int) },
                nameof(ComplexFabricator.IncrementRecipeQueueCount) => new[] { typeof(ComplexRecipe) },
                nameof(ComplexFabricator.DecrementRecipeQueueCount) => new[] { typeof(ComplexRecipe), typeof(bool) },
                _ => throw new InvalidOperationException("Unknown native fabricator queue entry.")
            };
            if (!target.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(expected))
                throw new InvalidOperationException("Native fabricator queue arguments changed.");
            CodeInstruction[] body = instructions?.ToArray()
                ?? throw new ArgumentNullException(nameof(instructions));
            MethodInfo[] calls = body.Where(instruction => instruction.opcode == OpCodes.Call
                    || instruction.opcode == OpCodes.Callvirt).Select(instruction => instruction.operand)
                .OfType<MethodInfo>().ToArray();
            if (calls.Count(call => call.DeclaringType == typeof(ComplexFabricator)
                    && call.Name == "RefreshQueue") != 1)
                throw new InvalidOperationException("Native queue entry no longer refreshes exactly once.");
            string internalMethod = target.Name == nameof(ComplexFabricator.SetRecipeQueueCount)
                ? "SetRecipeQueueCountInternal" : target.Name == nameof(ComplexFabricator.DecrementRecipeQueueCount)
                    ? "DecrementRecipeQueueCountInternal" : null;
            if (internalMethod != null && calls.Count(call => call.DeclaringType == typeof(ComplexFabricator)
                    && call.Name == internalMethod && call.IsPrivate) != 1)
                throw new InvalidOperationException("Native queue entry no longer invokes its exact private mutation.");
            if (internalMethod == null
                && (!body.Any(instruction => instruction.operand is FieldInfo field
                        && field.DeclaringType == typeof(ComplexFabricator) && field.Name == nameof(ComplexFabricator.QUEUE_INFINITE))
                    || !body.Any(instruction => instruction.operand is FieldInfo field
                        && field.DeclaringType == typeof(ComplexFabricator) && field.Name == nameof(ComplexFabricator.MAX_QUEUE_SIZE))
                    || calls.Count(call => call.DeclaringType == typeof(Dictionary<string, int>) && call.Name == "set_Item") != 3))
                throw new InvalidOperationException("Native queue increment finite/infinite mutation changed.");
        }

        internal static bool SetRecipeQueueCountPrefix(ComplexFabricator __instance, ComplexRecipe __0, int __1)
            => Enter("world.config.recipe-queue", __instance, __0, __1, string.Empty);

        internal static bool IncrementRecipeQueueCountPrefix(ComplexFabricator __instance, ComplexRecipe __0)
            => Enter("world.config.recipe-increment", __instance, __0, 1f, NativeFabricatorQueuePolicy.Increment);

        internal static bool DecrementRecipeQueueCountPrefix(ComplexFabricator __instance, ComplexRecipe __0, bool __1)
            => Enter("world.config.recipe-decrement", __instance, __0, __1 ? 1f : 0f, NativeFabricatorQueuePolicy.Decrement);

        private static bool Enter(string targetId, ComplexFabricator fabricator, ComplexRecipe recipe, float number, string action)
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(bindings.Require(targetId), () => Capture(fabricator, recipe, number, action))
                == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(ComplexFabricator fabricator, ComplexRecipe recipe, float number, string action)
        {
            if (fabricator == null || recipe == null || string.IsNullOrWhiteSpace(recipe.id)
                || !NativeWorldProposalTargetCapture.TryCapture(fabricator.gameObject, CommandScope.Building, out SyncTargetId target))
                throw new InvalidOperationException("Recipe queue intent has no exact lifecycle target or recipe.");
            var proposal = new BuildingConfigurationProposal(target, Grid.PosToCell(fabricator.gameObject),
                NetworkingHash.ForConfigKey(recipe.id), BuildingConfigurationKind.RecipeQueue,
                0, number, recipe.id, action, null);
            NativeFabricatorQueuePolicy.RequireSupported(fabricator.gameObject, proposal);
            return new NativeProposal(WorldContractIds.BuildingConfigProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.BuildingConfigProposal), Codec.Encode(proposal));
        }
    }
}
