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
    /// Swaps the number the three critter search-timer monitors offset their
    /// first deadline by, and changes nothing else about the timer.
    /// </summary>
    /// <remarks>
    /// A transpiler and not a prefix, for the reason the fall-speed key is one:
    /// the substitution is a single operand inside an expression whose other
    /// half is the game's own authored interval. `RefreshCallTime` is
    /// `nextCallTime = Time.time + Random.value * (callMaxInterval -
    /// callMinInterval) + callMinInterval`, and both `RefreshSearchTime`
    /// methods are `nextSearchTime = Time.time + Mathf.Lerp(searchMinInterval,
    /// searchMaxInterval, Random.value)`. Replacing the whole body would mean
    /// restating those intervals in this repository, where they could drift
    /// from the Def fields the game actually reads; replacing the one call
    /// leaves the range exactly as authored -- [120, 240) seconds for
    /// CallAdultMonitor, [60, 300) for SeedPlantingMonitor, [60, 120) for
    /// ClimbableTreeMonitor -- and leaves the `Time.time` half to the wall-clock
    /// substitution that already rewrote it to the canonical clock. The two
    /// transpilers see disjoint call sites and each asserts its own count, so
    /// they compose in either order.
    ///
    /// Exactly one draw is required per target, identified by the method it
    /// calls rather than by position. A second `Random` call appearing in one
    /// of these bodies means the monitor changed in a way this substitution has
    /// not been reasoned about, and that has to stop the install rather than
    /// silently rewrite whichever one came first.
    ///
    /// The salt is baked into the rewritten call as a literal, taken from the
    /// declaring type. It is not derived from anything reflective -- no type
    /// handle, no metadata token, no ordering -- because it ends up inside a
    /// per-entity hash whose value has to be the same number on two machines
    /// that loaded the same colony from different directories.
    /// </remarks>
    internal static class DeterministicSearchTimerOffsetPatch
    {
        internal const int ExpectedDrawCallCount = 1;

        /// <summary>
        /// Declaring type to salt, and the whole target set in one place.
        /// </summary>
        private static readonly Dictionary<string, int> SaltsByDeclaringType =
            new(StringComparer.Ordinal)
            {
                ["CallAdultMonitor+Instance"] =
                    CanonicalSearchTimerOffset.CallAdultSalt,
                ["SeedPlantingMonitor+Instance"] =
                    CanonicalSearchTimerOffset.SeedPlantingSalt,
                ["ClimbableTreeMonitor+Instance"] =
                    CanonicalSearchTimerOffset.ClimbableTreeSalt,
            };

        private static MethodInfo _drawMethod;

        /// <summary>
        /// Pins the exact `UnityEngine.Random.value` getter the transpiler
        /// looks for, and proves the target still holds exactly one call to it
        /// and is a shape this repository is allowed to patch.
        /// </summary>
        internal static MethodBase TargetMethod(MethodInfo refresh)
        {
            if (refresh == null) throw new ArgumentNullException(nameof(refresh));
            MethodInfo draw = AccessTools.PropertyGetter(
                    typeof(UnityEngine.Random), nameof(UnityEngine.Random.value))
                ?? throw new MissingMethodException(
                    "Native UnityEngine.Random.value is unavailable.");
            if (_drawMethod != null && !Equals(_drawMethod, draw))
                throw new InvalidOperationException(
                    "Native Random.value target changed after bootstrap binding.");
            _drawMethod = draw;
            RequireSaltedShape(refresh);
            int calls = PatchProcessor.GetOriginalInstructions(refresh)
                .Count(instruction => instruction.Calls(draw));
            if (calls != ExpectedDrawCallCount)
                throw new InvalidOperationException(
                    "Native search-timer draw callsites drifted in "
                    + refresh.DeclaringType?.FullName + "::" + refresh.Name
                    + ": " + calls + "/" + ExpectedDrawCallCount + ".");
            return refresh;
        }

        /// <summary>
        /// Refuses the two shapes Mono shares one native code body across, and
        /// the case where the salt table does not name this target.
        /// </summary>
        /// <remarks>
        /// The three monitors derive from `GameStateMachine&lt;,,,&gt;`, so the
        /// generic check is not decoration. What saves them is that each
        /// `Instance` is its own non-generic nested class of its own
        /// non-generic monitor and declares this method itself; a target that
        /// stopped being either would be one Mono shares a code body for, and
        /// patching it would fire the prefix for every other instantiation with
        /// mismatched arguments.
        /// </remarks>
        private static void RequireSaltedShape(MethodInfo refresh)
        {
            if (refresh.IsGenericMethod || refresh.ContainsGenericParameters
                || refresh.DeclaringType is not { } declaring
                || declaring.IsGenericType)
                throw new InvalidOperationException(
                    "Native search-timer target has an unpatchable generic shape: "
                    + refresh.DeclaringType?.FullName + "::" + refresh.Name + ".");
            if (!SaltsByDeclaringType.ContainsKey(declaring.FullName ?? string.Empty))
                throw new InvalidOperationException(
                    "Native search-timer target has no declared salt: "
                    + declaring.FullName + "::" + refresh.Name + ".");
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo draw = _drawMethod
                ?? throw new InvalidOperationException(
                    "Native Random.value target was not bound by bootstrap.");
            if (!SaltsByDeclaringType.TryGetValue(
                    __originalMethod?.DeclaringType?.FullName ?? string.Empty,
                    out int salt))
                throw new InvalidOperationException(
                    "Native search-timer transpiler reached an unsalted target: "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ".");
            MethodInfo replacement = AccessTools.Method(
                typeof(CanonicalSearchTimerOffset),
                nameof(CanonicalSearchTimerOffset.UnitInterval),
                new[] { typeof(StateMachine.Instance), typeof(int) });
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(draw))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // The original leaves one float on the stack and takes nothing,
                // so the substitute pushes its own two arguments and returns
                // the same one float: the surrounding Lerp or multiply-add is
                // untouched. `this` widens to StateMachine.Instance without a
                // cast -- every one of these Instance types derives from it.
                var receiver = new CodeInstruction(OpCodes.Ldarg_0);
                receiver.labels.AddRange(instruction.labels);
                receiver.blocks.AddRange(instruction.blocks);
                yield return receiver;
                yield return new CodeInstruction(OpCodes.Ldc_I4, salt);
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
            if (replacements != ExpectedDrawCallCount)
                throw new InvalidOperationException(
                    "Expected exactly one native search-timer draw in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + replacements + ".");
        }
    }
}
