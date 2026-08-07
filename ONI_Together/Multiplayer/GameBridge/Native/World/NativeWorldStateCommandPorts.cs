using System;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class NativeWorldStateCommandPorts :
        IAssignmentNativePort,
        IBuildingConfigurationNativePort,
        IEntityNameNativePort,
        IResearchNativePort,
        IRedAlertNativePort,
        IGameplaySpeedNativePort
    {
        private readonly NativeTargetHandlePort _targets;
        private readonly IHarmonyExecutionPermitIssuer _permitIssuer;
        private readonly WorldHarmonyIngressBindings _ingress;

        public NativeWorldStateCommandPorts(
            NativeTargetHandlePort targets,
            IHarmonyExecutionPermitIssuer permitIssuer,
            WorldHarmonyIngressBindings ingress)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _permitIssuer = permitIssuer ?? throw new ArgumentNullException(nameof(permitIssuer));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        }

        public void Apply(
            AssignmentCommit commit,
            ResolvedEntityTarget target,
            ResolvedEntityTarget assignee)
        {
            if (commit == null || target == null)
                throw new ArgumentNullException(commit == null ? nameof(commit) : nameof(target));
            GameObject gameObject = _targets.Require(target);
            if (Grid.PosToCell(gameObject) != commit.Cell)
                throw new InvalidOperationException("Assignment cell does not match the lifecycle target.");
            Assignable assignable = gameObject.GetComponent<Assignable>()
                ?? throw new InvalidOperationException("Native assignment target has no Assignable component.");
            IAssignableIdentity identity = ResolveAssignee(commit, assignable, assignee);
            AssignableSlotInstance slot = ResolveSlot(assignable, identity, commit.SlotId);
            if (identity != null && !assignable.CanAssignTo(identity))
                throw new InvalidOperationException("Native assignment target rejects the assignee.");
            if (assignable.IsAssigned())
                Execute("world.assignment.unassign", assignable.Unassign);
            if (identity != null)
            {
                if (slot == null)
                    Execute("world.assignment.assign-default", () => assignable.Assign(identity));
                else
                    Execute("world.assignment.assign-slot", () => assignable.Assign(identity, slot));
            }
        }

        public void Apply(
            BuildingConfigurationCommit commit,
            ResolvedEntityTarget target)
        {
            if (commit == null || target == null)
                throw new ArgumentNullException(commit == null ? nameof(commit) : nameof(target));
            GameObject gameObject = _targets.Require(target);
            if (Grid.PosToCell(gameObject) != commit.Cell)
                throw new InvalidOperationException("Building configuration cell does not match target.");
            NativeBuildingConfigurationHandlers.Apply(
                gameObject, commit, _permitIssuer, _ingress);
        }

        public void Apply(EntityNameCommit commit, ResolvedEntityTarget target)
        {
            if (commit == null || target == null)
                throw new ArgumentNullException(commit == null ? nameof(commit) : nameof(target));
            ApplyName(_targets.Require(target), commit.Name);
        }

        public void Apply(ResearchCommit commit)
        {
            if (commit == null) throw new ArgumentNullException(nameof(commit));
            Tech tech = Db.Get()?.Techs?.TryGet(commit.TechnologyId)
                ?? throw new InvalidOperationException("Unknown Native technology id.");
            TechInstance instance = Research.Instance?.Get(tech)
                ?? throw new InvalidOperationException("Native research state is unavailable.");
            if (!instance.IsComplete())
                Research.Instance.SetActiveResearch(tech, true);
        }

        public void Apply(RedAlertCommit commit)
        {
            if (commit == null) throw new ArgumentNullException(nameof(commit));
            WorldContainer world = ClusterManager.Instance?.GetWorld(commit.WorldId)
                ?? throw new InvalidOperationException("Native world is unavailable.");
            world.AlertManager.ToggleRedAlert(commit.Enabled);
        }

        public void Apply(GameplaySpeedCommit commit)
        {
            if (commit == null) throw new ArgumentNullException(nameof(commit));
            SpeedControlScreen screen = SpeedControlScreen.Instance
                ?? throw new InvalidOperationException("Native speed control is unavailable.");
            bool shouldPause = commit.Speed == GameplaySpeed.Paused;
            if (screen.IsPaused != shouldPause)
                Execute("world.speed.toggle-pause", () => screen.TogglePause(false));
            if (!shouldPause)
                Execute("world.speed.set", () => screen.SetSpeed((int)commit.Speed));
        }

        private IAssignableIdentity ResolveAssignee(
            AssignmentCommit commit,
            Assignable assignable,
            ResolvedEntityTarget resolved)
            => commit.AssigneeKind switch
            {
                WorldAssigneeKind.None => null,
                WorldAssigneeKind.Entity => ResolveEntityAssignee(resolved),
                WorldAssigneeKind.Group => Game.Instance.assignmentManager.assignment_groups
                    .TryGetValue(commit.GroupId, out AssignmentGroup group)
                        ? group
                        : throw new InvalidOperationException("Unknown Native assignment group."),
                WorldAssigneeKind.Room => Game.Instance.roomProber
                    .GetRoomOfGameObject(assignable.gameObject)
                    ?? throw new InvalidOperationException("Assignment target has no current room."),
                _ => throw new ArgumentOutOfRangeException(nameof(commit.AssigneeKind))
            };

        private IAssignableIdentity ResolveEntityAssignee(ResolvedEntityTarget resolved)
        {
            if (resolved == null)
                throw new InvalidOperationException("Entity assignment has no resolved assignee.");
            GameObject gameObject = _targets.Require(resolved);
            MinionIdentity minion = gameObject.GetComponent<MinionIdentity>();
            return minion?.GetSoleOwner()?.GetComponent<MinionAssignablesProxy>()
                ?? (IAssignableIdentity)minion
                ?? gameObject.GetComponent<StoredMinionIdentity>()
                ?? gameObject.GetComponent<IAssignableIdentity>()
                ?? throw new InvalidOperationException("Native entity is not assignable.");
        }

        private static AssignableSlotInstance ResolveSlot(
            Assignable assignable,
            IAssignableIdentity identity,
            string slotId)
        {
            if (identity == null || string.IsNullOrEmpty(slotId))
                return null;
            Ownables owner = identity.GetSoleOwner();
            if (owner == null)
                throw new InvalidOperationException("Native assignment assignee has no ownable slots.");
            AssignableSlotInstance[] slots = owner.GetSlots(assignable.slot);
            return slots?.FirstOrDefault(slot =>
                string.Equals(slot.ID, slotId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException("Unknown Native assignment slot.");
        }

        private void ApplyName(GameObject gameObject, string name)
        {
            MinionIdentity minion = gameObject.GetComponent<MinionIdentity>();
            if (minion != null)
            {
                Execute("world.name.minion-set", () => minion.SetName(name));
                return;
            }
            UserNameable nameable = gameObject.GetComponent<UserNameable>()
                ?? throw new InvalidOperationException("Native target is not nameable.");
            Execute("world.name.user-set", () => nameable.SetName(name));
        }

        private void Execute(string targetId, System.Action action)
        {
            using IDisposable permit = _permitIssuer.PermitExecution(_ingress.Require(targetId));
            action();
        }
    }
}
