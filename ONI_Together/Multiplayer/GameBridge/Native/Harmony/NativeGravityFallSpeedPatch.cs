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
    /// Swaps the key `GravityComponents.FixedUpdate` derives liquid fall speed
    /// from, and changes nothing else in the loop.
    /// </summary>
    /// <remarks>
    /// A transpiler and not a prefix because the substitution is one operand in
    /// the middle of a hundred-line method: the loop reads
    /// `transform.GetInstanceID() % 1000` to build a per-entity jitter, and
    /// everything before and after it -- the Euler step, the liquid test, the
    /// solid and wall collisions, the landing trigger -- is exactly what the
    /// game already does and must keep doing. There is no argument to rewrite
    /// and no result to intercept.
    ///
    /// The instruction is identified by the method it calls, not by its
    /// position, and exactly one call is required: `GetInstanceID` appears once
    /// in this method today, and a second one appearing means the game changed
    /// in a way this substitution has not been reasoned about, which must stop
    /// the install rather than silently rewrite the wrong one.
    /// </remarks>
    internal static class DeterministicGravityFallSpeedPatch
    {
        internal const int ExpectedInstanceIdCallCount = 1;

        private static MethodInfo _instanceIdMethod;

        /// <summary>
        /// Pins the exact `UnityEngine.Object.GetInstanceID` the transpiler
        /// looks for, and proves the target still contains it before anything
        /// is rewritten.
        /// </summary>
        internal static MethodBase TargetMethod(MethodInfo fixedUpdate)
        {
            if (fixedUpdate == null)
                throw new ArgumentNullException(nameof(fixedUpdate));
            MethodInfo instanceId = AccessTools.Method(
                    typeof(UnityEngine.Object),
                    nameof(UnityEngine.Object.GetInstanceID))
                ?? throw new MissingMethodException(
                    "Native UnityEngine.Object.GetInstanceID is unavailable.");
            if (_instanceIdMethod != null && !Equals(_instanceIdMethod, instanceId))
                throw new InvalidOperationException(
                    "Native GetInstanceID target changed after bootstrap binding.");
            _instanceIdMethod = instanceId;
            int calls = Count(fixedUpdate, instanceId);
            if (calls != ExpectedInstanceIdCallCount)
                throw new InvalidOperationException(
                    "Native GravityComponents.FixedUpdate instance-id callsites drifted: "
                    + calls + "/" + ExpectedInstanceIdCallCount + ".");
            return fixedUpdate;
        }

        private static int Count(MethodInfo target, MethodInfo instanceId)
        {
            IReadOnlyList<CodeInstruction> instructions =
                PatchProcessor.GetOriginalInstructions(target);
            return instructions.Count(instruction => instruction.Calls(instanceId));
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo instanceId = _instanceIdMethod
                ?? throw new InvalidOperationException(
                    "Native GetInstanceID target was not bound by bootstrap.");
            MethodInfo replacement = AccessTools.Method(
                typeof(CanonicalFallSpeedKey),
                nameof(CanonicalFallSpeedKey.Read),
                new[] { typeof(Transform) });
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(instanceId))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // The receiver already on the stack is the GravityComponent's
                // own Transform field, so the substitute takes a Transform and
                // the surrounding `% 1000` arithmetic is untouched.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (replacements != ExpectedInstanceIdCallCount)
                throw new InvalidOperationException(
                    "Expected exactly one native instance-id read in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + replacements + ".");
        }
    }
}
