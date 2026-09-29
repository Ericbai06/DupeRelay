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
    /// Replaces the two render clocks `AnimEventManager.Update` reads, and
    /// nothing else in it.
    /// </summary>
    /// <remarks>
    /// The method is four statements: sample Time.deltaTime, sample
    /// Time.unscaledDeltaTime, run the inner pass once for the game animations
    /// with the first and once for the UI animations with the second, then drain
    /// the list of animations that finished and call TriggerStop on each. The
    /// two samples are the only render-clocked things in it, and they are what
    /// has to change; the drain must keep happening in the same call that
    /// produced the list, or a game animation would finish on the canonical pass
    /// and raise AnimQueueComplete on some later rendered frame.
    ///
    /// So this is a transpiler and not a prefix: a prefix could only refuse the
    /// whole method, which would take the UI half and the drain with it -- and
    /// the UI half is what keeps the loading screen animating while a joiner
    /// loads a world, at a point where no canonical sub-step is running.
    ///
    /// Exactly one of each read is required. A second appearing means the method
    /// grew a third clock this substitution has not been reasoned about, which
    /// must stop the install.
    /// </remarks>
    internal static class DeterministicAnimationClockPatch
    {
        internal const int ExpectedDeltaTimeCallCount = 1;
        internal const int ExpectedUnscaledDeltaTimeCallCount = 1;

        private static MethodInfo _deltaTime;
        private static MethodInfo _unscaledDeltaTime;

        internal static MethodBase TargetMethod(MethodInfo animEventUpdate)
        {
            if (animEventUpdate == null)
                throw new ArgumentNullException(nameof(animEventUpdate));
            MethodInfo delta = Getter(nameof(UnityEngine.Time.deltaTime));
            MethodInfo unscaled = Getter(nameof(UnityEngine.Time.unscaledDeltaTime));
            if ((_deltaTime != null && !Equals(_deltaTime, delta))
                || (_unscaledDeltaTime != null && !Equals(_unscaledDeltaTime, unscaled)))
                throw new InvalidOperationException(
                    "Native Time delta targets changed after bootstrap binding.");
            _deltaTime = delta;
            _unscaledDeltaTime = unscaled;
            IReadOnlyList<CodeInstruction> instructions =
                PatchProcessor.GetOriginalInstructions(animEventUpdate);
            int deltaCalls = instructions.Count(
                instruction => instruction.Calls(delta));
            int unscaledCalls = instructions.Count(
                instruction => instruction.Calls(unscaled));
            if (deltaCalls != ExpectedDeltaTimeCallCount
                || unscaledCalls != ExpectedUnscaledDeltaTimeCallCount)
                throw new InvalidOperationException(
                    "Native AnimEventManager.Update clock reads drifted: deltaTime="
                    + deltaCalls + "/" + ExpectedDeltaTimeCallCount
                    + ", unscaledDeltaTime=" + unscaledCalls + "/"
                    + ExpectedUnscaledDeltaTimeCallCount + ".");
            return animEventUpdate;
        }

        private static MethodInfo Getter(string propertyName)
            => AccessTools.PropertyGetter(typeof(UnityEngine.Time), propertyName)
                ?? throw new MissingMethodException(
                    "Native UnityEngine.Time." + propertyName + " is unavailable.");

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo delta = _deltaTime;
            MethodInfo unscaled = _unscaledDeltaTime;
            if (delta == null || unscaled == null)
                throw new InvalidOperationException(
                    "Native Time delta targets were not bound by bootstrap.");
            MethodInfo simulation = AccessTools.Method(
                typeof(CanonicalAnimationClock),
                nameof(CanonicalAnimationClock.SimulationDeltaTime));
            MethodInfo presentation = AccessTools.Method(
                typeof(CanonicalAnimationClock),
                nameof(CanonicalAnimationClock.PresentationDeltaTime));
            int simulationRewrites = 0;
            int presentationRewrites = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                MethodInfo replacement = null;
                if (instruction.Calls(delta))
                {
                    replacement = simulation;
                    simulationRewrites++;
                }
                else if (instruction.Calls(unscaled))
                {
                    replacement = presentation;
                    presentationRewrites++;
                }
                if (replacement == null)
                {
                    yield return instruction;
                    continue;
                }
                // Both properties are static and take nothing, so the substitute
                // is the same shape: the stack is untouched either side of it.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (simulationRewrites != ExpectedDeltaTimeCallCount
                || presentationRewrites != ExpectedUnscaledDeltaTimeCallCount)
                throw new InvalidOperationException(
                    "Expected exactly one of each native clock read in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + simulationRewrites
                    + " and " + presentationRewrites + ".");
        }
    }
}
