using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Substitutes the one visibility read inside `FlopStates.FlopForward`, and
    /// leaves `KBatchedAnimController.IsVisible` itself alone.
    /// </summary>
    /// <remarks>
    /// Scoped to this call site on purpose. `IsVisible` is what the renderer
    /// culls by and what a dozen presentation paths ask; answering it globally
    /// would either stop the game drawing or make every anim update at once.
    /// The defect is not that the flag exists, it is that one SIM_33ms update
    /// action which writes `transform.SetPosition` reads it.
    ///
    /// A transpiler rather than a prefix because the read sits inside the guard
    /// of the method's only branch: there is no argument to rewrite, no result
    /// to intercept, and re-implementing the branch would mean copying the
    /// movement, the cell test and the direction flip along with it.
    ///
    /// Exactly one call is required. A second `IsVisible` appearing in this
    /// method means the game changed in a way this substitution has not been
    /// reasoned about, and that must stop the install rather than silently
    /// rewrite whichever one came first.
    /// </remarks>
    internal static class DeterministicFlopVisibilityPatch
    {
        internal const int ExpectedVisibilityCallCount = 1;

        private static MethodInfo _isVisibleMethod;

        internal static MethodBase TargetMethod(MethodInfo flopForward)
        {
            if (flopForward == null)
                throw new ArgumentNullException(nameof(flopForward));
            MethodInfo isVisible = AccessTools.Method(
                    typeof(KBatchedAnimController),
                    nameof(KBatchedAnimController.IsVisible))
                ?? throw new MissingMethodException(
                    "Native KBatchedAnimController.IsVisible is unavailable.");
            if (_isVisibleMethod != null && !Equals(_isVisibleMethod, isVisible))
                throw new InvalidOperationException(
                    "Native IsVisible target changed after bootstrap binding.");
            _isVisibleMethod = isVisible;
            int calls = PatchProcessor.GetOriginalInstructions(flopForward)
                .Count(instruction => instruction.Calls(isVisible));
            if (calls != ExpectedVisibilityCallCount)
                throw new InvalidOperationException(
                    "Native FlopStates.FlopForward visibility callsites drifted: "
                    + calls + "/" + ExpectedVisibilityCallCount + ".");
            return flopForward;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo isVisible = _isVisibleMethod
                ?? throw new InvalidOperationException(
                    "Native IsVisible target was not bound by bootstrap.");
            MethodInfo replacement = AccessTools.Method(
                typeof(CanonicalFlopVisibility),
                nameof(CanonicalFlopVisibility.Read),
                new[] { typeof(KBatchedAnimController) });
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(isVisible))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // The controller the original was about to ask is already the
                // receiver on the stack, so the substitute takes it as its one
                // argument and the guard around it is untouched.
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
