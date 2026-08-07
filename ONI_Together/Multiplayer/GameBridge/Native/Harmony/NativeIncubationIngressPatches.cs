using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class DeterministicIncubationSaveMembershipPatch
    {
        private const int UnregisterChainLength = 5;

        internal static IEnumerable<CodeInstruction> SpawnBabyTranspiler(
            IEnumerable<CodeInstruction> instructions)
            => RewriteSpawnBabySaveMembership(instructions);

        internal static bool SpawnBabyPrefix(IncubationMonitor.Instance __0)
            => DeterministicIncubationTransitionPatch.EnterObservation(
                __0,
                IncubationTransitionCommit.TransitionPhase.Complete,
                "world.incubation.spawn-baby");

        private static IReadOnlyList<CodeInstruction> RewriteSpawnBabySaveMembership(
            IEnumerable<CodeInstruction> instructions)
        {
            var rewritten = instructions?
                .Select(instruction => new CodeInstruction(instruction))
                .ToList()
                ?? throw new ArgumentNullException(nameof(instructions));
            var matches = new List<int>();
            for (int index = 0;
                index <= rewritten.Count - UnregisterChainLength;
                index++)
            {
                if (IsEarlySaveUnregisterChain(rewritten, index))
                    matches.Add(index);
            }
            if (matches.Count != 1)
                throw new InvalidProgramException(
                    "Native IncubationMonitor.SpawnBaby must contain exactly "
                    + "one SaveLoader.saveManager.Unregister(egg) chain; "
                    + $"found {matches.Count}");
            int start = matches[0];
            for (int index = start;
                index < start + UnregisterChainLength;
                index++)
            {
                if (rewritten[index].labels.Count != 0
                    || rewritten[index].blocks.Count != 0)
                    throw new InvalidProgramException(
                        "Native SpawnBaby early egg unregister chain "
                        + "unexpectedly owns control-flow metadata");
            }
            rewritten.RemoveRange(start, UnregisterChainLength);
            return rewritten;
        }

        private static bool IsEarlySaveUnregisterChain(
            IReadOnlyList<CodeInstruction> instructions,
            int start)
            => IsSaveLoaderInstanceGetter(instructions[start])
                && instructions[start + 1].opcode == OpCodes.Ldfld
                && instructions[start + 1].operand is FieldInfo manager
                && manager.DeclaringType == typeof(SaveLoader)
                && manager.FieldType == typeof(SaveManager)
                && manager.Name == "saveManager"
                && instructions[start + 2].opcode == OpCodes.Ldarg_0
                && IsEggSaveRootGetter(instructions[start + 3])
                && IsSaveManagerUnregister(instructions[start + 4]);

        private static bool IsSaveLoaderInstanceGetter(CodeInstruction instruction)
            => instruction.opcode == OpCodes.Call
                && instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(SaveLoader)
                && method.Name == "get_Instance"
                && method.ReturnType == typeof(SaveLoader)
                && method.GetParameters().Length == 0;

        private static bool IsEggSaveRootGetter(CodeInstruction instruction)
        {
            if (instruction.opcode != OpCodes.Callvirt
                || instruction.operand is not MethodInfo method
                || method.DeclaringType != typeof(StateMachine.Instance)
                || method.Name != nameof(StateMachine.Instance.GetComponent)
                || !method.IsGenericMethod
                || method.GetParameters().Length != 0)
                return false;
            Type[] arguments = method.GetGenericArguments();
            return arguments.Length == 1 && arguments[0] == typeof(SaveLoadRoot);
        }

        private static bool IsSaveManagerUnregister(CodeInstruction instruction)
        {
            MethodInfo unregister = AccessTools.DeclaredMethod(
                typeof(SaveManager), nameof(SaveManager.Unregister),
                new[] { typeof(SaveLoadRoot) });
            return unregister != null
                && instruction.opcode == OpCodes.Callvirt
                && Equals(instruction.operand, unregister);
        }
    }

    internal static class DeterministicIncubationTransitionPatch
    {
        /// <summary>
        /// Prefix for the static, non-generic
        /// <c>IncubationMonitor.IsReadyToHatch(Instance)</c>, which
        /// <c>InitializeStates</c> installs as the transition condition into
        /// <c>hatching_pre</c>. The predicate is polled, so a Start observation is
        /// only taken when it would answer true; a false answer is not a transition
        /// and must reach no observer.
        ///
        /// This is a postfix, not a prefix: a prefix would have to evaluate the
        /// predicate itself to know whether a transition is pending, and calling
        /// IsReadyToHatch from its own patch recurses. The postfix reads the answer
        /// the original already computed, and suppression rewrites <c>__result</c> so
        /// the native transition never fires.
        /// </summary>
        internal static void IsReadyToHatchPostfix(
            IncubationMonitor.Instance __0,
            ref bool __result)
        {
            if (!__result || __0?.sm == null)
                return;
            if (EnterObservation(
                    __0,
                    IncubationTransitionCommit.TransitionPhase.Start,
                    "world.incubation.go-to"))
                return;
            __result = false;
        }

        internal static bool EnterObservation(
            IncubationMonitor.Instance instance,
            IncubationTransitionCommit.TransitionPhase phase,
            string targetId)
            => NativeObservationIngress.ResolveIncubationDisposition() switch
            {
                ProductionNativeIncubationIngressDisposition.NoInstalledSessionRunOriginal => true,
                ProductionNativeIncubationIngressDisposition.CommandExecutionRunOriginal => true,
                ProductionNativeIncubationIngressDisposition.HostLiveCaptureAndSkipOriginal
                    => CaptureHostObservation(instance, phase, targetId),
                ProductionNativeIncubationIngressDisposition.SkipOriginal => false,
                _ => throw new InvalidOperationException(
                    "Native incubation ingress policy returned an unknown disposition.")
            };

        private static bool CaptureHostObservation(
            IncubationMonitor.Instance instance,
            IncubationTransitionCommit.TransitionPhase phase,
            string targetId)
        {
            if (!TryCreateCapture(instance, phase, targetId,
                out HostNativeObservationCapture capture, out string failure))
            {
                throw new InvalidOperationException(
                    "Could not queue authoritative incubation transition: " + failure);
            }
            return NativeObservationIngress.EnterIncubation(capture, targetId);
        }

        private static bool TryCreateCapture(
            IncubationMonitor.Instance instance,
            IncubationTransitionCommit.TransitionPhase phase,
            string targetId,
            out HostNativeObservationCapture capture,
            out string failure)
        {
            capture = null;
            failure = string.Empty;
            if (instance?.gameObject == null
                || instance.gameObject.IsNullOrDestroyed()
                || instance.sm == null
                || instance.def == null)
            {
                failure = "incubation state machine is unavailable";
                return false;
            }
            if (!NativeWorldProposalTargetCapture.TryCapture(
                instance.gameObject, CommandScope.Building,
                out SyncTargetId incubatorTarget))
            {
                failure = "incubation receiver has no exact Native building target";
                return false;
            }
            GameObject spawnedPrefab = Assets.GetPrefab(instance.def.spawnedCreature);
            int spawnedPrefabHash = spawnedPrefab == null
                ? 0
                : spawnedPrefab.PrefabID().GetHashCode();
            if (spawnedPrefabHash == 0)
            {
                failure = "spawned-creature prefab is unavailable";
                return false;
            }
            try
            {
                int worldId = incubatorTarget.WorldId;
                var parameters = new NativeIncubationCaptureParameters(
                    NativeIncubationCaptureParameters.SchemaId,
                    incubatorTarget,
                    instance.def.spawnedCreature.ToString(),
                    spawnedPrefabHash,
                    phase);
                capture = new HostNativeObservationCapture(
                    NativeObservationIngress.RequireIncubationDescriptor(targetId),
                    HostNativeReceiverClassification.IncubationStateMachine,
                    HostNativeCaptureCodecs.EncodeIncubation(parameters),
                    new HostNativeWorldPrefabFacts(
                        worldId, incubatorTarget.PrefabHash),
                    new HostNativeLocalCorrelation(
                        "incubation-transition:"
                        + worldId.ToString(CultureInfo.InvariantCulture) + ":"
                        + incubatorTarget.NetId.ToString(CultureInfo.InvariantCulture) + ":"
                        + incubatorTarget.LifecycleRevision.ToString(CultureInfo.InvariantCulture) + ":"
                        + incubatorTarget.PrefabHash.ToString(CultureInfo.InvariantCulture) + ":"
                        + spawnedPrefabHash.ToString(CultureInfo.InvariantCulture) + ":"
                        + ((int)phase).ToString(CultureInfo.InvariantCulture)));
            }
            catch (Exception error)
            {
                failure = $"{error.GetType().Name}: {error.Message}";
                return false;
            }
            StateMachine.BaseState current = instance.GetCurrentState();
            StateMachine.BaseState expected =
                phase == IncubationTransitionCommit.TransitionPhase.Start
                    ? instance.sm.hatching_pre
                    : instance.sm.hatching_pst;
            if (ReferenceEquals(current, expected))
                return true;
            if (phase == IncubationTransitionCommit.TransitionPhase.Start
                && ReferenceEquals(current, instance.sm.hatching_pst)
                || phase == IncubationTransitionCommit.TransitionPhase.Complete
                && current == null)
                return false;
            failure = "incubation source state is not authoritative";
            return false;
        }
    }
}
