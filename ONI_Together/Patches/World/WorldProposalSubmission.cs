using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration;
using ONI_Together.Multiplayer.Integration.Modules.World;
using ONI_Together.Networking;
using UnityEngine;

namespace ONI_Together.Patches.World
{
    internal static class WorldProposalSubmission
    {
        private static long _nextCausalSequence;

        internal static bool SubmitAssignment(
            Assignable assignable,
            IAssignableIdentity assignee,
            AssignableSlotInstance slot = null)
        {
            if (!TryCaptureAssignment(
                    assignable, assignee, slot, out AssignmentProposal proposal))
                return false;
            return Submit(
                slot != null
                    ? "world.assignment.assign-slot"
                    : assignee == null
                        ? "world.assignment.unassign"
                        : "world.assignment.assign-default",
                WorldContractIds.AssignmentProposal,
                proposal);
        }

        internal static bool SubmitEntityName(GameObject target, string name)
            => NativeWorldProposalTargetCapture.TryCapture(
                   target, CommandScope.Entity, out SyncTargetId targetId)
               && Submit(
                   target.GetComponent<MinionIdentity>() != null
                       ? "world.name.minion-set"
                       : "world.name.user-set",
                   WorldContractIds.EntityNameProposal,
                   new EntityNameProposal(targetId, name));

        internal static bool SubmitResearch(string technologyId)
            => Submit(
                "world.research.click",
                WorldContractIds.ResearchProposal,
                new ResearchProposal(technologyId));

        internal static bool SubmitRedAlert(int worldId, bool enabled)
            => Submit(
                "world.red-alert.click",
                WorldContractIds.RedAlertProposal,
                new RedAlertProposal(worldId, enabled));

        internal static bool SubmitGameplaySpeed(string targetId, GameplaySpeed speed)
            => Submit(
                targetId,
                WorldContractIds.GameplaySpeedProposal,
                new GameplaySpeedProposal(speed));

        internal static bool SubmitBuildingConfiguration(
            NativeBuildingConfigurationIntent intent)
            => intent?.Target != null
               && SubmitBuildingConfiguration(intent.Target, intent);

        internal static bool SubmitBuildingConfiguration(
            SyncTargetId target,
            NativeBuildingConfigurationIntent intent)
        {
            if (intent == null
                || !NativeBuildingConfigurationHandlers.TryGetProposalTargetId(
                    intent.ConfigHash,
                    intent.ConfigType,
                    out string targetId))
            {
                return false;
            }
            return SubmitBuildingConfiguration(targetId, target, intent);
        }

        internal static bool SubmitBuildingConfiguration(
            string targetId,
            NativeBuildingConfigurationIntent intent)
        {
            if (intent?.Target == null)
                return false;
            return SubmitBuildingConfiguration(targetId, intent.Target, intent);
        }

        internal static bool SubmitBuildingConfiguration(
            string targetId,
            SyncTargetId target,
            NativeBuildingConfigurationIntent intent)
        {
            if (intent == null
                || string.IsNullOrWhiteSpace(targetId)
                || target?.Scope != CommandScope.Building
                || intent.NetId != 0
                || intent.ReferenceNetId != 0
                || intent.Target != null && !intent.Target.Equals(target)
                || !TryUseTypedReference(intent, out SyncTargetId reference))
            {
                return false;
            }
            var proposal = new BuildingConfigurationProposal(
                target,
                intent.Cell,
                intent.ConfigHash,
                intent.ConfigType,
                intent.SliderIndex,
                intent.Value,
                intent.StringValue ?? string.Empty,
                intent.SecondaryStringValue ?? string.Empty,
                reference);
            return Submit(
                targetId,
                WorldContractIds.BuildingConfigProposal,
                proposal);
        }

        private static bool Submit<TProposal>(
            string targetId,
            ProposalRegistryId proposalId,
            TProposal proposal)
            where TProposal : ICommandProposal
        {
            WorldHarmonyIngressBindings bindings = RequireBindings();
            return NativeHarmonyBootstrap.ShouldRunOriginal(
                bindings.Require(targetId),
                () => new NativeProposal(
                    proposalId,
                    NextCausalKey(proposalId),
                    new WorldProposalCodec<TProposal>().Encode(proposal)));
        }

        private static WorldHarmonyIngressBindings RequireBindings()
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(
                    out WorldHarmonyIngressBindings bindings))
                throw new InvalidOperationException(
                    "Exact Native World ingress bindings are unavailable.");
            return bindings;
        }

        private static string NextCausalKey(ProposalRegistryId proposalId)
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException(
                    "World proposal causal sequence overflowed.");
            return proposalId.Value + ":" +
                   sequence.ToString(CultureInfo.InvariantCulture);
        }

        private static bool TryUseTypedReference(
            NativeBuildingConfigurationIntent intent,
            out SyncTargetId reference)
        {
            reference = intent.ReferenceTarget;
            return intent.ReferenceNetId == 0;
        }

        private static bool TryCaptureAssignment(
            Assignable assignable,
            IAssignableIdentity assignee,
            AssignableSlotInstance slot,
            out AssignmentProposal proposal)
        {
            proposal = null;
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    assignable?.gameObject,
                    CommandScope.Entity,
                    out SyncTargetId target)
                || !TryCaptureAssignee(
                    assignee,
                    out WorldAssigneeKind kind,
                    out SyncTargetId assigneeTarget,
                    out string groupId))
                return false;
            proposal = new AssignmentProposal(
                target,
                Grid.PosToCell(assignable.gameObject),
                kind,
                assigneeTarget,
                groupId,
                slot?.ID ?? string.Empty);
            return true;
        }

        private static bool TryCaptureAssignee(
            IAssignableIdentity assignee,
            out WorldAssigneeKind kind,
            out SyncTargetId target,
            out string groupId)
        {
            target = null;
            groupId = string.Empty;
            if (assignee == null)
            {
                kind = WorldAssigneeKind.None;
                return true;
            }
            if (assignee is AssignmentGroup group)
            {
                kind = WorldAssigneeKind.Group;
                groupId = group.id;
                return !string.IsNullOrWhiteSpace(groupId);
            }
            if (assignee is Room)
            {
                kind = WorldAssigneeKind.Room;
                return true;
            }
            GameObject gameObject = assignee is MinionAssignablesProxy proxy
                ? proxy.GetTargetGameObject()
                : (assignee as KMonoBehaviour)?.gameObject;
            kind = WorldAssigneeKind.Entity;
            return NativeWorldProposalTargetCapture.TryCapture(
                gameObject, CommandScope.Entity, out target);
        }
    }
}
