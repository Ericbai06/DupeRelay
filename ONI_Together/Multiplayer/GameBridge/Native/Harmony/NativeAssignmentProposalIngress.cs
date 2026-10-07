using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeAssignmentProposalIngress
    {
        private static readonly WorldProposalCodec<AssignmentProposal> Codec = new();
        [ThreadStatic] private static Assignable _effectTarget;
        [ThreadStatic] private static string _effectId;
        [ThreadStatic] private static bool _effectEntered;

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            MethodInfo change = catalog.Get("world.assignment.change");
            var body = PatchProcessor.GetOriginalInstructions(change).ToArray();
            if (change.DeclaringType != typeof(AssignableSideScreen) || change.Name != "ChangeAssignment"
                || change.IsStatic || !change.IsPrivate || change.ReturnType != typeof(void)
                || !change.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(IAssignableIdentity) })
                || body.Count(i => i.operand is MethodInfo call && call.DeclaringType == typeof(Assignable) && call.Name == nameof(Assignable.Unassign)) != 1
                || body.Count(i => i.operand is MethodInfo call && call.DeclaringType == typeof(Assignable) && call.Name == nameof(Assignable.Assign)) != 1)
                throw new InvalidOperationException("Native assignment side screen mutation boundary changed.");
            MethodInfo prefix = AccessTools.Method(typeof(NativeAssignmentProposalIngress), nameof(ChangePrefix));
            harmony.Patch(change, prefix: new HarmonyMethod(prefix));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, change, prefix);
            harmony.Patch(catalog.Get("world.assignment.assign-default"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeAssignmentProposalIngress), nameof(AssignDefaultPrefix))));
            harmony.Patch(catalog.Get("world.assignment.assign-slot"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeAssignmentProposalIngress), nameof(AssignSlotPrefix))));
            harmony.Patch(catalog.Get("world.assignment.unassign"), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeAssignmentProposalIngress), nameof(UnassignPrefix))));
        }

        internal static bool ChangePrefix(AssignableSideScreen __instance, IAssignableIdentity __0)
        {
            if (NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) return false;
            if (!CanonicalSessionWindow.IsOpen) return true;
            if (NativeWorldReloadWindow.IsOpen || !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)) return false;
            return bridge.Enter(bindings.Require("world.assignment.change"), () => Capture(__instance, __0)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(AssignableSideScreen screen, IAssignableIdentity requested)
        {
            Assignable assignable = screen == null ? null : screen.targetAssignable;
            if (assignable == null || !ReferenceEquals(assignable, assignable.gameObject.GetComponent<Assignable>())
                || assignable.GetComponent<EntityPreview>() != null || DebugHandler.InstantBuildMode
                || !assignable.CanBeAssigned || !NativeWorldProposalTargetCapture.TryCapture(assignable.gameObject, CommandScope.Entity, out SyncTargetId target))
                throw new InvalidOperationException("Assignment intent has no exact live assignable target.");
            WorldAssigneeKind kind = WorldAssigneeKind.None;
            SyncTargetId assignee = null;
            string groupId = string.Empty;
            if (requested != null)
            {
                if (requested is AssignmentGroup group) { kind = WorldAssigneeKind.Group; groupId = group.id; }
                else if (requested is Room) kind = WorldAssigneeKind.Room;
                else
                {
                    // GetTargetGameObject can restore a proxy. Capture only its already resolved identity.
                    IAssignableIdentity actual = requested is MinionAssignablesProxy proxy ? proxy.target : requested;
                    KMonoBehaviour mono = actual as KMonoBehaviour;
                    if (mono == null || !NativeWorldProposalTargetCapture.TryCapture(mono.gameObject, CommandScope.Entity, out assignee))
                        throw new InvalidOperationException("Assignment assignee has no exact live canonical identity.");
                    kind = WorldAssigneeKind.Entity;
                }
                if (!assignable.CanAssignTo(requested)) throw new InvalidOperationException("Assignment target rejects the requested identity.");
            }
            var proposal = new AssignmentProposal(target, Grid.PosToCell(assignable.gameObject), kind, assignee, groupId, string.Empty);
            return new NativeProposal(WorldContractIds.AssignmentProposal, NativeProposalCausalKeys.Next(WorldContractIds.AssignmentProposal), Codec.Encode(proposal));
        }

        internal static void ExecuteEffect(Assignable target, string targetId, System.Action action)
        {
            Assignable previous = _effectTarget; string previousId = _effectId; bool entered = _effectEntered;
            _effectTarget = target; _effectId = targetId; _effectEntered = false;
            try { action(); }
            finally { _effectTarget = previous; _effectId = previousId; _effectEntered = entered; }
        }
        internal static bool AssignDefaultPrefix(Assignable __instance) => EnterEffect(__instance, "world.assignment.assign-default");
        internal static bool AssignSlotPrefix(Assignable __instance) => EnterEffect(__instance, "world.assignment.assign-slot");
        internal static bool UnassignPrefix(Assignable __instance) => EnterEffect(__instance, "world.assignment.unassign");

        private static bool EnterEffect(Assignable instance, string targetId)
        {
            // Lifecycle restore, auto-assignment and native old-slot release remain original effects.
            if (_effectTarget == null || _effectId != targetId || _effectEntered) return true;
            // Ownable.Assign releases the prior bed before entering its base
            // method. That bed may itself fall back to public assignment. It
            // remains a native side effect and cannot consume this target's permit.
            if (!ReferenceEquals(_effectTarget, instance)) return true;
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)
                || !bridge.IsExecutingRegistration(WorldContractIds.AssignmentCommit) || !bridge.HasExecutionPermitForIngress(targetId))
                throw new InvalidOperationException("Canonical assignment effect has no exact execution permit.");
            _effectEntered = true;
            return bridge.EnterStrict(bindings.Require(targetId), () => throw new InvalidOperationException("Assignment effects cannot become player proposals.")) == HarmonyCallDisposition.RunOriginal;
        }
    }
}
