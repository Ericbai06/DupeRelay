using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Substitutes the one visibility read inside
    /// `FallingWater.SpawnLiquidTopDecor`, and leaves
    /// `CameraController.IsVisiblePos` itself alone.
    /// </summary>
    /// <remarks>
    /// Deliberately the same shape as
    /// <see cref="DeterministicFlopVisibilityPatch"/>, because it is the same
    /// defect one layer down: a camera read reached from a simulation path,
    /// where the surrounding method cannot simply be refused. Refusing
    /// `SpawnLiquidTopDecor` outright would answer false as well, but it would
    /// also skip the `Grid.IsValidCell` and `Grid.Element` tests that decide
    /// whether there is anything to decorate -- and those are canonical and
    /// harmless. A transpiler changes only the term that is not.
    ///
    /// `IsVisiblePos` has seven callers in the game assembly and six of them
    /// are audio and FX culling, so the substitution is scoped to this call
    /// site rather than applied to the method.
    ///
    /// Exactly one call is required. A second `IsVisiblePos` appearing in this
    /// method means the game changed in a way this substitution has not been
    /// reasoned about, and that must stop the install rather than silently
    /// rewrite whichever one came first.
    /// </remarks>
    internal static class DeterministicLiquidDecorVisibilityPatch
    {
        internal const int ExpectedVisibilityCallCount = 1;

        private static MethodInfo _isVisiblePosMethod;

        internal static MethodBase TargetMethod(MethodInfo spawnLiquidTopDecor)
        {
            if (spawnLiquidTopDecor == null)
                throw new ArgumentNullException(nameof(spawnLiquidTopDecor));
            MethodInfo isVisiblePos = AccessTools.Method(
                    typeof(CameraController),
                    nameof(CameraController.IsVisiblePos),
                    new[] { typeof(Vector3) })
                ?? throw new MissingMethodException(
                    "Native CameraController.IsVisiblePos is unavailable.");
            if (_isVisiblePosMethod != null
                && !Equals(_isVisiblePosMethod, isVisiblePos))
                throw new InvalidOperationException(
                    "Native IsVisiblePos target changed after bootstrap binding.");
            _isVisiblePosMethod = isVisiblePos;
            int calls = PatchProcessor.GetOriginalInstructions(spawnLiquidTopDecor)
                .Count(instruction => instruction.Calls(isVisiblePos));
            if (calls != ExpectedVisibilityCallCount)
                throw new InvalidOperationException(
                    "Native FallingWater.SpawnLiquidTopDecor visibility callsites "
                    + "drifted: " + calls + "/" + ExpectedVisibilityCallCount + ".");
            return spawnLiquidTopDecor;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo isVisiblePos = _isVisiblePosMethod
                ?? throw new InvalidOperationException(
                    "Native IsVisiblePos target was not bound by bootstrap.");
            MethodInfo replacement = AccessTools.Method(
                typeof(CanonicalLiquidDecorVisibility),
                nameof(CanonicalLiquidDecorVisibility.Read),
                new[] { typeof(CameraController), typeof(Vector3) });
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(isVisiblePos))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // The controller and the position the original was about to ask
                // with are already on the stack in that order, so the static
                // substitute takes them as its two arguments and the surrounding
                // guard is untouched.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (replacements != ExpectedVisibilityCallCount)
                throw new InvalidOperationException(
                    "Expected exactly one native visibility read in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + replacements + ".");
        }
    }
}
