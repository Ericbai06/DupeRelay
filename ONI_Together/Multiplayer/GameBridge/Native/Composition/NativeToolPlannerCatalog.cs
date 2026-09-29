using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal sealed class NativeToolPlannerCatalog
    {
        private readonly NativeBuildToolProductionPorts _ports;

        internal NativeToolPlannerCatalog(NativeBuildToolProductionPorts ports)
            => _ports = ports ?? throw new ArgumentNullException(nameof(ports));

        internal void Register(HostCommandPlannerRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.Add(NativeToolRegistrationIds.BuildProposal, new BuildPlanner(_ports));
            builder.Add(NativeToolRegistrationIds.CellRangeProposal,
                new CellRangePlanner(_ports.CellRangeTargets));
            builder.Add(NativeToolRegistrationIds.BuildingLifecycleProposal,
                new BuildingLifecyclePlanner(_ports.BuildingLifecycleTargets));
            builder.Add(NativeToolRegistrationIds.CopySettingsProposal,
                new CopySettingsPlanner(_ports.CopySettingsTargets));
            builder.Add(NativeToolRegistrationIds.MoveProposal,
                new MovePlanner(_ports.MoveTargets, _ports.MovePlanning));
            builder.Add(NativeToolRegistrationIds.EntityPriorityProposal,
                new EntityPriorityPlanner(_ports.EntityPriorityTargets));
        }

        private sealed class BuildPlanner : IHostCommandPlanner<BuildProposal>
        {
            private readonly IBuildPlanningReadPort _planning;
            private readonly IBuildingIdentityReservationPort _reservations;
            private readonly BuildCommitPlanFactory _commits;

            internal BuildPlanner(NativeBuildToolProductionPorts ports)
            {
                _planning = ports.BuildPlanning;
                _reservations = ports.BuildingReservations;
                _commits = ports.BuildPlans;
            }

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                BuildProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                BuildPlanningResult planning = _planning.Validate(proposal);
                EntityIdentityReservationResult identities = _reservations.Reserve(
                    proposal, planning, reservations);
                IReadOnlyList<BuildCommit> commits = _commits.Create(
                    proposal, planning, identities);
                var commands = new PreparedCommand[commits.Count];
                for (int index = 0; index < commits.Count; index++)
                    commands[index] = new PreparedCommand(
                        NativeToolRegistrationIds.BuildCommit,
                        commits[index].Identity.ToTarget(CommandScope.Building),
                        commits[index]);
                return new HostCommandPlan(commands);
            }
        }

        private sealed class CellRangePlanner
            : IHostCommandPlanner<CellRangeToolProposal>
        {
            private readonly NativeCellRangeTargetPort _targets;

            internal CellRangePlanner(NativeCellRangeTargetPort targets)
                => _targets = targets ?? throw new ArgumentNullException(nameof(targets));

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                CellRangeToolProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                RequirePriority(proposal.Priority);
                return proposal.Action switch
                {
                    CellRangeToolAction.Attack => PlanArea(
                        NativeToolRegistrationIds.AreaAttackCommit, proposal),
                    CellRangeToolAction.Capture => PlanArea(
                        NativeToolRegistrationIds.AreaCaptureCommit, proposal),
                    CellRangeToolAction.Disconnect => PlanDisconnect(proposal),
                    CellRangeToolAction.Dig => PlanDig(proposal),
                    CellRangeToolAction.Cancel => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragCancelCommit,
                        CellDragToolKind.Cancel, proposal),
                    CellRangeToolAction.Clear => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragClearCommit,
                        CellDragToolKind.Clear, proposal),
                    CellRangeToolAction.Deconstruct => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragDeconstructCommit,
                        CellDragToolKind.Deconstruct, proposal),
                    CellRangeToolAction.Disinfect => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragDisinfectCommit,
                        CellDragToolKind.Disinfect, proposal),
                    CellRangeToolAction.EmptyPipe => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragEmptyPipeCommit,
                        CellDragToolKind.EmptyPipe, proposal),
                    CellRangeToolAction.Harvest => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragHarvestCommit,
                        CellDragToolKind.Harvest, proposal),
                    CellRangeToolAction.Mop => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragMopCommit,
                        CellDragToolKind.Mop, proposal),
                    CellRangeToolAction.CellPriority => PlanCellDrag(
                        NativeToolRegistrationIds.CellDragPrioritizeCommit,
                        CellDragToolKind.Prioritize, proposal),
                    _ => throw new ArgumentOutOfRangeException(nameof(proposal.Action))
                };
            }

            private HostCommandPlan PlanArea(
                RegistryId registrationId,
                CellRangeToolProposal proposal)
            {
                var commit = new AreaToolCommit(
                    proposal.WorldId, proposal.CellStart, proposal.CellEnd,
                    proposal.Min, proposal.Max, proposal.Priority);
                SyncTargetId target = proposal.ToProposalTarget();
                RequireCellTarget(_targets, commit, target);
                return PlanOne(registrationId, target, commit);
            }

            private HostCommandPlan PlanDisconnect(CellRangeToolProposal proposal)
            {
                var commit = new DisconnectCommit(
                    proposal.WorldId, proposal.CellStart, proposal.CellEnd,
                    proposal.Min, proposal.Max);
                SyncTargetId target = proposal.ToProposalTarget();
                RequireCellTarget(_targets, commit, target);
                return PlanOne(NativeToolRegistrationIds.DisconnectCommit, target, commit);
            }

            private HostCommandPlan PlanDig(CellRangeToolProposal proposal)
            {
                RequirePointProposal(proposal, "Dig");
                var commit = new DigCommit(
                    proposal.WorldId, proposal.CellStart, proposal.AnimationDelay,
                    proposal.Priority);
                SyncTargetId target = CellTarget(proposal.WorldId, proposal.CellStart);
                RequireCellTarget(_targets, commit, target);
                return PlanOne(NativeToolRegistrationIds.DigCommit, target, commit);
            }

            private HostCommandPlan PlanCellDrag(
                RegistryId registrationId,
                CellDragToolKind kind,
                CellRangeToolProposal proposal)
            {
                var commands = new List<PreparedCommand>();
                for (int cell = proposal.CellStart; ; cell++)
                {
                    int distance = AddDistance(proposal.DistanceFromOrigin,
                        cell - proposal.CellStart);
                    var commit = new CellDragCommit(
                        kind, proposal.WorldId, cell, distance,
                        proposal.Priority, proposal.EnabledFilters);
                    SyncTargetId target = CellTarget(proposal.WorldId, cell);
                    RequireCellTarget(_targets, commit, target);
                    commands.Add(new PreparedCommand(registrationId, target, commit));
                    if (cell == proposal.CellEnd)
                        break;
                }
                return new HostCommandPlan(commands);
            }
        }

        private sealed class BuildingLifecyclePlanner
            : IHostCommandPlanner<BuildingLifecycleProposal>
        {
            private readonly IdentityLookupTargetResolver<BuildingLifecycleCommit>
                _targets;

            internal BuildingLifecyclePlanner(
                IdentityLookupTargetResolver<BuildingLifecycleCommit> targets)
                => _targets = targets ?? throw new ArgumentNullException(nameof(targets));

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                BuildingLifecycleProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                RequireScope(proposal.Target, CommandScope.Building);
                var commit = new BuildingLifecycleCommit(proposal.Action);
                RequireExistingTarget(_targets, commit, proposal.Target);
                RegistryId registrationId = proposal.Action switch
                {
                    BuildingLifecycleAction.QueueDeconstruction =>
                        NativeToolRegistrationIds.BuildingQueueDeconstructionCommit,
                    BuildingLifecycleAction.CancelDeconstruction =>
                        NativeToolRegistrationIds.BuildingCancelDeconstructionCommit,
                    BuildingLifecycleAction.CancelConstruction =>
                        NativeToolRegistrationIds.BuildingCancelConstructionCommit,
                    _ => throw new ArgumentOutOfRangeException(nameof(proposal.Action))
                };
                return PlanOne(registrationId, proposal.Target, commit);
            }
        }

        private sealed class CopySettingsPlanner
            : IHostCommandPlanner<CopySettingsProposal>
        {
            private readonly CopySettingsTargetResolver _targets;

            internal CopySettingsPlanner(CopySettingsTargetResolver targets)
                => _targets = targets ?? throw new ArgumentNullException(nameof(targets));

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                CopySettingsProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                var commit = new CopySettingsCommit(proposal.Source);
                RequireExistingTarget(_targets, commit, proposal.Destination);
                return PlanOne(NativeToolRegistrationIds.CopySettingsCommit,
                    proposal.Destination, commit);
            }
        }

        private sealed class MovePlanner : IHostCommandPlanner<MoveProposal>
        {
            private readonly IdentityLookupTargetResolver<MoveCommit> _targets;
            private readonly IMovePlanningReadPort _planning;

            internal MovePlanner(
                IdentityLookupTargetResolver<MoveCommit> targets,
                IMovePlanningReadPort planning)
            {
                _targets = targets ?? throw new ArgumentNullException(nameof(targets));
                _planning = planning ?? throw new ArgumentNullException(nameof(planning));
            }

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                MoveProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                RequireScope(proposal.Target, CommandScope.Entity);
                var commit = new MoveCommit(
                    proposal.DestinationWorldId, proposal.Cell);
                RequireExistingTarget(_targets, commit, proposal.Target);
                MovePlanningResult route = _planning.Plan(proposal.Target);
                return PlanOne(route.ExecutionRegistrationId, proposal.Target, commit);
            }
        }

        private sealed class EntityPriorityPlanner
            : IHostCommandPlanner<EntityPriorityProposal>
        {
            private readonly IdentityLookupTargetResolver<EntityPriorityCommit>
                _targets;

            internal EntityPriorityPlanner(
                IdentityLookupTargetResolver<EntityPriorityCommit> targets)
                => _targets = targets ?? throw new ArgumentNullException(nameof(targets));

            public HostCommandPlan Plan(
                TrustedProposalIngress ingress,
                EntityPriorityProposal proposal,
                HostPlanningSnapshot snapshot,
                IAuthorityPlanReservationCollector reservations)
            {
                RequirePlanningInputs(ingress, proposal, snapshot, reservations);
                RequireScope(proposal.Target, CommandScope.Entity);
                RequirePriority(proposal.Priority);
                var commit = new EntityPriorityCommit(proposal.Priority);
                RequireExistingTarget(_targets, commit, proposal.Target);
                return PlanOne(NativeToolRegistrationIds.EntityPriorityCommit,
                    proposal.Target, commit);
            }
        }

        private static HostCommandPlan PlanOne(
            RegistryId registrationId,
            SyncTargetId target,
            ICommandPayload payload)
            => new HostCommandPlan(new[]
            {
                new PreparedCommand(registrationId, target, payload)
            });

        private static SyncTargetId CellTarget(int worldId, int cell)
            => SyncTargetId.Cells(worldId, cell, cell);

        private static void RequirePlanningInputs<TProposal>(
            TrustedProposalIngress ingress,
            TProposal proposal,
            HostPlanningSnapshot snapshot,
            IAuthorityPlanReservationCollector reservations)
            where TProposal : ICommandProposal
        {
            if (ingress == null) throw new ArgumentNullException(nameof(ingress));
            if (proposal == null) throw new ArgumentNullException(nameof(proposal));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (reservations == null) throw new ArgumentNullException(nameof(reservations));
        }

        private static int AddDistance(int baseDistance, int offset)
        {
            if (baseDistance > int.MaxValue - offset)
                throw new InvalidOperationException(
                    "Cell-drag distance exceeds the Native integer range.");
            return baseDistance + offset;
        }

        private static void RequirePointProposal(
            CellRangeToolProposal proposal,
            string action)
        {
            if (proposal.CellStart != proposal.CellEnd)
                throw new InvalidOperationException(
                    action + " requires exactly one target cell.");
        }

        private static void RequireScope(
            SyncTargetId target,
            CommandScope expectedScope)
        {
            if (target == null || target.Scope != expectedScope)
                throw new InvalidOperationException(
                    "Tool proposal target scope does not match the native operation.");
        }

        private static void RequirePriority(ToolPriority priority)
        {
            if (priority == null)
                throw new ArgumentNullException(nameof(priority));
            PriorityScreen.PriorityClass priorityClass =
                (PriorityScreen.PriorityClass)priority.PriorityClass;
            bool valid = priorityClass switch
            {
                PriorityScreen.PriorityClass.basic => priority.PriorityValue >= 1
                    && priority.PriorityValue <= 9,
                PriorityScreen.PriorityClass.high => priority.PriorityValue >= 1
                    && priority.PriorityValue <= 9,
                PriorityScreen.PriorityClass.topPriority => priority.PriorityValue == 1,
                _ => false
            };
            if (!valid)
                throw new InvalidOperationException("Tool priority is invalid.");
        }

        private static void RequireCellTarget<TPayload>(
            ICellRangeTargetPort<TPayload> targets,
            TPayload payload,
            SyncTargetId target)
            where TPayload : ICommandPayload
        {
            if (!targets.TryResolve(payload, target, out _,
                    out TargetResolutionFailure failure))
                throw new InvalidOperationException(
                    "Cell-range target resolution failed: " + failure + ".");
        }

        private static void RequireExistingTarget<TPayload>(
            ISyncTargetResolver<TPayload, ResolvedEntityTarget> targets,
            TPayload payload,
            SyncTargetId target)
            where TPayload : ICommandPayload
        {
            if (!targets.TryResolve(payload, target, out _,
                    out TargetResolutionFailure failure))
                throw new InvalidOperationException(
                    "Lifecycle target resolution failed: " + failure + ".");
        }
    }
}
