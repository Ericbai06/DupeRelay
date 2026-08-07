using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class ResolvedSocialGlobalTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }
        public ResolvedSocialGlobalTarget(SyncTargetId targetId)
            => TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
    }

    public sealed class SocialExecutionCatalog
    {
        private readonly IScheduleNativePort _schedules;
        private readonly ISocialEntityTargetPort _assignmentTargets;
        private readonly NativeMutationGate _gate;

        public SocialExecutionCatalog(
            IScheduleNativePort schedules,
            ISocialEntityTargetPort assignmentTargets,
            NativeMutationGate gate)
        {
            _schedules = schedules ?? throw new ArgumentNullException(nameof(schedules));
            _assignmentTargets = assignmentTargets ?? throw new ArgumentNullException(nameof(assignmentTargets));
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        }

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add(builder, SocialContractIds.ScheduleAddCommit, 2201,
                new SocialCommandCodec<ScheduleAddCommit>(), "social.schedule-add.execute.v1",
                new Executor<ScheduleAddCommit>((value, target) => _schedules.Add(value)));
            Add(builder, SocialContractIds.ScheduleDeleteCommit, 2202,
                new SocialCommandCodec<ScheduleDeleteCommit>(), "social.schedule-delete.execute.v1",
                new Executor<ScheduleDeleteCommit>((value, target) => _schedules.Delete(value)));
            Add(builder, SocialContractIds.ScheduleBlockCommit, 2203,
                new SocialCommandCodec<ScheduleBlockCommit>(), "social.schedule-block.execute.v1",
                new Executor<ScheduleBlockCommit>((value, target) => _schedules.SetBlock(value)));
            Add(builder, SocialContractIds.ScheduleDetailsCommit, 2204,
                new SocialCommandCodec<ScheduleDetailsCommit>(), "social.schedule-details.execute.v1",
                new Executor<ScheduleDetailsCommit>((value, target) => _schedules.SetDetails(value)));
            Add(builder, SocialContractIds.ScheduleRowCommit, 2205,
                new SocialCommandCodec<ScheduleRowCommit>(), "social.schedule-row.execute.v1",
                new Executor<ScheduleRowCommit>((value, target) => _schedules.MutateRow(value)));
            AddAssignment(builder);
        }

        private void Add<TPayload>(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ITypedCommandExecutor<TPayload, ResolvedSocialGlobalTarget> executor)
            where TPayload : ICommandPayload
        {
            string schemaId = "social.command.canonical-json.v1/" + typeof(TPayload).Name
                + "/social.global-target.v1/social.schedule-executor.v1";
            var descriptor = new SyncCommandDescriptor(
                handlerId, schemaId, "native.2025.759664/" + handlerId);
            var binding = new SyncHandlerBinding<TPayload, ResolvedSocialGlobalTarget>(
                AuthorityPolicy.AnyReadyPeer,
                new SyncPayloadBinding<TPayload>(new SyncCodecBinding<TPayload>(
                    "social.command.canonical-json.v1/" + typeof(TPayload).Name, codec)),
                new SyncExecutionBinding<TPayload, ResolvedSocialGlobalTarget>(
                    new SyncTargetBinding<TPayload, ResolvedSocialGlobalTarget>(
                        "social.global-target.v1/" + typeof(TPayload).Name,
                        new GlobalResolver<TPayload>()),
                    new SyncExecutorBinding<TPayload, ResolvedSocialGlobalTarget>(
                        "social.executor.v1/" + typeof(TPayload).Name,
                        new NativeMutationCommandExecutor<TPayload, ResolvedSocialGlobalTarget>(
                            _gate, executor))));
            builder.Add(new SyncRegistration<TPayload, ResolvedSocialGlobalTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), CommandScope.Global),
                descriptor,
                binding));
        }

        private void AddAssignment(SyncRegistryBuilder builder)
        {
            const string handlerId = "social.schedule-assignment.execute.v1";
            var descriptor = new SyncCommandDescriptor(
                handlerId,
                "social.command.canonical-json.v1/ScheduleAssignmentCommit/social.entity-target.v1/social.schedule-executor.v1",
                "native.2025.759664/" + handlerId);
            var binding = new SyncHandlerBinding<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                AuthorityPolicy.AnyReadyPeer,
                new SyncPayloadBinding<ScheduleAssignmentCommit>(
                    new SyncCodecBinding<ScheduleAssignmentCommit>(
                        "social.command.canonical-json.v1/ScheduleAssignmentCommit",
                        new SocialCommandCodec<ScheduleAssignmentCommit>())),
                new SyncExecutionBinding<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                    new SyncTargetBinding<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                        "social.entity-target.v1/ScheduleAssignmentCommit",
                        new AssignmentResolver(_assignmentTargets)),
                    new SyncExecutorBinding<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                        "social.schedule-executor.v1/ScheduleAssignmentCommit",
                        new NativeMutationCommandExecutor<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                            _gate,
                            new AssignmentExecutor(_schedules)))));
            builder.Add(new SyncRegistration<ScheduleAssignmentCommit, ResolvedEntityTarget>(
                new SyncRegistrationIdentity(
                    SocialContractIds.ScheduleAssignmentCommit,
                    new CommandKind(2206),
                    CommandScope.Entity),
                descriptor,
                binding));
        }

        private sealed class AssignmentResolver
            : ISyncTargetResolver<ScheduleAssignmentCommit, ResolvedEntityTarget>
        {
            private readonly ISocialEntityTargetPort _targets;
            internal AssignmentResolver(ISocialEntityTargetPort targets) => _targets = targets;
            public bool TryResolve(
                ScheduleAssignmentCommit payload,
                SyncTargetId target,
                out ResolvedEntityTarget resolvedTarget,
                out TargetResolutionFailure failure)
            {
                if (!payload.MinionTarget.Equals(target))
                {
                    resolvedTarget = null;
                    failure = TargetResolutionFailure.RevisionMismatch;
                    return false;
                }
                return _targets.TryResolve(target, out resolvedTarget, out failure);
            }
        }

        private sealed class AssignmentExecutor
            : ITypedCommandExecutor<ScheduleAssignmentCommit, ResolvedEntityTarget>
        {
            private readonly IScheduleNativePort _schedules;
            internal AssignmentExecutor(IScheduleNativePort schedules) => _schedules = schedules;
            public CommandExecutionResult Execute(
                ScheduleAssignmentCommit payload,
                ResolvedEntityTarget target,
                CommandExecutionContext context)
            {
                _schedules.Assign(payload, target);
                return CommandExecutionResult.Success;
            }
        }

        private sealed class GlobalResolver<TPayload>
            : ISyncTargetResolver<TPayload, ResolvedSocialGlobalTarget>
            where TPayload : ICommandPayload
        {
            public bool TryResolve(TPayload payload, SyncTargetId target, out ResolvedSocialGlobalTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                if (target != null && target.Equals(SyncTargetId.Global()))
                {
                    resolvedTarget = new ResolvedSocialGlobalTarget(target);
                    failure = TargetResolutionFailure.None;
                    return true;
                }
                resolvedTarget = null;
                failure = TargetResolutionFailure.ScopeMismatch;
                return false;
            }
        }

        private sealed class Executor<TPayload>
            : ITypedCommandExecutor<TPayload, ResolvedSocialGlobalTarget>
            where TPayload : ICommandPayload
        {
            private readonly Action<TPayload, ResolvedSocialGlobalTarget> _apply;
            internal Executor(Action<TPayload, ResolvedSocialGlobalTarget> apply) => _apply = apply;
            public CommandExecutionResult Execute(TPayload payload, ResolvedSocialGlobalTarget target, CommandExecutionContext context)
            {
                _apply(payload, target);
                return CommandExecutionResult.Success;
            }
        }
    }
}
