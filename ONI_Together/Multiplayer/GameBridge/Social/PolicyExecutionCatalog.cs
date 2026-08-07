using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class PolicyExecutionCatalog
    {
        private readonly ISocialEntityTargetPort _targets;
        private readonly IOutfitNativePort _outfits;
        private readonly IConsumablePolicyNativePort _consumables;
        private readonly IDuplicantPolicyNativePort _duplicants;
        private readonly NativeMutationGate _gate;

        public PolicyExecutionCatalog(
            ISocialEntityTargetPort targets,
            IOutfitNativePort outfits,
            IConsumablePolicyNativePort consumables,
            IDuplicantPolicyNativePort duplicants,
            NativeMutationGate gate)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _outfits = outfits ?? throw new ArgumentNullException(nameof(outfits));
            _consumables = consumables ?? throw new ArgumentNullException(nameof(consumables));
            _duplicants = duplicants ?? throw new ArgumentNullException(nameof(duplicants));
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        }

        public void Register(SyncRegistryBuilder builder)
        {
            AddEntity(builder, SocialContractIds.MinionOutfitCommit, 2210,
                new SocialCommandCodec<MinionOutfitCommit>(), "social.minion-outfit.execute.v1",
                new EntityExecutor<MinionOutfitCommit>((p, t) => _outfits.WriteMinion(p, t)));
            AddGlobal(builder, SocialContractIds.OutfitTemplateWriteCommit, 2211,
                new SocialCommandCodec<OutfitTemplateWriteCommit>(), "social.outfit-template-write.execute.v1",
                new GlobalExecutor<OutfitTemplateWriteCommit>(p => _outfits.WriteTemplate(p)));
            AddGlobal(builder, SocialContractIds.OutfitTemplateMutationCommit, 2212,
                new SocialCommandCodec<OutfitTemplateMutationCommit>(), "social.outfit-template-mutation.execute.v1",
                new GlobalExecutor<OutfitTemplateMutationCommit>(p => _outfits.MutateTemplate(p)));
            AddGlobal(builder, SocialContractIds.ConsumableDefaultCommit, 2213,
                new SocialCommandCodec<ConsumableDefaultCommit>(), "social.consumable-default.execute.v1",
                new GlobalExecutor<ConsumableDefaultCommit>(p => _consumables.WriteDefault(p)));
            AddEntity(builder, SocialContractIds.ConsumableMinionCommit, 2214,
                new SocialCommandCodec<ConsumableMinionCommit>(), "social.consumable-minion.execute.v1",
                new EntityExecutor<ConsumableMinionCommit>((p, t) => _consumables.WriteMinion(p, t)));
            AddEntity(builder, SocialContractIds.DuplicantPriorityCommit, 2215,
                new SocialCommandCodec<DuplicantPriorityCommit>(), "social.duplicant-priority.execute.v1",
                new EntityExecutor<DuplicantPriorityCommit>((p, t) => _duplicants.SetPriority(p, t)));
            AddEntity(builder, SocialContractIds.SkillHatCommit, 2216,
                new SocialCommandCodec<SkillHatCommit>(), "social.skill-hat.execute.v1",
                new EntityExecutor<SkillHatCommit>((p, t) => _duplicants.SetSkillHat(p, t)));
            AddEntity(builder, SocialContractIds.SkillMasteryCommit, 2217,
                new SocialCommandCodec<SkillMasteryCommit>(), "social.skill-mastery.execute.v1",
                new EntityExecutor<SkillMasteryCommit>((p, t) => _duplicants.SetSkillMastery(p, t)));
        }

        private void AddEntity<TPayload>(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ITypedCommandExecutor<TPayload, ResolvedEntityTarget> executor)
            where TPayload : ICommandPayload
            => builder.Add(Create(
                id, kind, CommandScope.Entity, codec, handlerId,
                new EntityResolver<TPayload>(_targets), executor));

        private void AddGlobal<TPayload>(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ITypedCommandExecutor<TPayload, ResolvedSocialGlobalTarget> executor)
            where TPayload : ICommandPayload
            => builder.Add(Create(
                id, kind, CommandScope.Global, codec, handlerId,
                new GlobalResolver<TPayload>(), executor));

        private ISyncRegistration Create<TPayload, TTarget>(
            RegistryId id,
            int kind,
            CommandScope scope,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ISyncTargetResolver<TPayload, TTarget> resolver,
            ITypedCommandExecutor<TPayload, TTarget> executor)
            where TPayload : ICommandPayload
            where TTarget : IResolvedSyncTarget
        {
            string schemaId = "social.command.canonical-json.v1/" + typeof(TPayload).Name
                + "/social.target.v1/" + typeof(TTarget).Name
                + "/social.executor.v1";
            var descriptor = new SyncCommandDescriptor(
                handlerId, schemaId, "native.2025.759664/" + handlerId);
            var binding = new SyncHandlerBinding<TPayload, TTarget>(
                AuthorityPolicy.AnyReadyPeer,
                new SyncPayloadBinding<TPayload>(new SyncCodecBinding<TPayload>(
                    "social.command.canonical-json.v1/" + typeof(TPayload).Name, codec)),
                new SyncExecutionBinding<TPayload, TTarget>(
                    new SyncTargetBinding<TPayload, TTarget>(
                        "social.target.v1/" + typeof(TPayload).Name, resolver),
                    new SyncExecutorBinding<TPayload, TTarget>(
                        "social.executor.v1/" + typeof(TPayload).Name,
                        new NativeMutationCommandExecutor<TPayload, TTarget>(_gate, executor))));
            return new SyncRegistration<TPayload, TTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), scope),
                descriptor, binding);
        }

        private sealed class EntityResolver<TPayload> : ISyncTargetResolver<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly ISocialEntityTargetPort _targets;
            internal EntityResolver(ISocialEntityTargetPort targets) => _targets = targets;
            public bool TryResolve(TPayload payload, SyncTargetId target, out ResolvedEntityTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                SyncTargetId payloadTarget = payload switch
                {
                    MinionOutfitCommit value => value.MinionTarget,
                    ConsumableMinionCommit value => value.MinionTarget,
                    DuplicantPriorityCommit value => value.MinionTarget,
                    SkillHatCommit value => value.MinionTarget,
                    SkillMasteryCommit value => value.MinionTarget,
                    _ => throw new InvalidOperationException("Unsupported entity policy payload.")
                };
                if (!payloadTarget.Equals(target))
                {
                    resolvedTarget = null;
                    failure = TargetResolutionFailure.RevisionMismatch;
                    return false;
                }
                return _targets.TryResolve(target, out resolvedTarget, out failure);
            }
        }

        private sealed class GlobalResolver<TPayload> : ISyncTargetResolver<TPayload, ResolvedSocialGlobalTarget>
            where TPayload : ICommandPayload
        {
            public bool TryResolve(TPayload payload, SyncTargetId target, out ResolvedSocialGlobalTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                if (target != null && target.Equals(SyncTargetId.Global()))
                { resolvedTarget = new ResolvedSocialGlobalTarget(target); failure = TargetResolutionFailure.None; return true; }
                resolvedTarget = null; failure = TargetResolutionFailure.ScopeMismatch; return false;
            }
        }

        private sealed class EntityExecutor<TPayload> : ITypedCommandExecutor<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly Action<TPayload, ResolvedEntityTarget> _apply;
            internal EntityExecutor(Action<TPayload, ResolvedEntityTarget> apply) => _apply = apply;
            public CommandExecutionResult Execute(TPayload payload, ResolvedEntityTarget target, CommandExecutionContext context)
            { _apply(payload, target); return CommandExecutionResult.Success; }
        }

        private sealed class GlobalExecutor<TPayload> : ITypedCommandExecutor<TPayload, ResolvedSocialGlobalTarget>
            where TPayload : ICommandPayload
        {
            private readonly Action<TPayload> _apply;
            internal GlobalExecutor(Action<TPayload> apply) => _apply = apply;
            public CommandExecutionResult Execute(TPayload payload, ResolvedSocialGlobalTarget target, CommandExecutionContext context)
            { _apply(payload); return CommandExecutionResult.Success; }
        }
    }
}
