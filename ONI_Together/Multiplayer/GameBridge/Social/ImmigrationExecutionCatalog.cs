using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class ImmigrationExecutionCatalog
    {
        private readonly IImmigrationTargetPort _targets;
        private readonly IImmigrationNativePort _native;
        private readonly NativeMutationGate _gate;

        public ImmigrationExecutionCatalog(IImmigrationTargetPort targets,
            IImmigrationNativePort native, NativeMutationGate gate)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _native = native ?? throw new ArgumentNullException(nameof(native));
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        }

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add(builder, SocialContractIds.ImmigrationSelectionCommit, 2207,
                "social.immigration-selection.execute.v1",
                new Executor<ImmigrantSelectionCommit>((value, target) => _native.ApplySelection(value, target)));
            Add(builder, SocialContractIds.ImmigrantOfferCommit, 2208,
                "social.immigrant-offer.execute.v1",
                new Executor<ImmigrantOfferCommit>((value, target) => _native.ApplyOffer(value, target)));
        }

        private void Add<TPayload>(SyncRegistryBuilder builder, RegistryId id, int kind,
            string handlerId, ITypedCommandExecutor<TPayload, ResolvedEntityTarget> executor)
            where TPayload : ICommandPayload
        {
            string schemaId = "social.command.canonical-json.v1/" + typeof(TPayload).Name
                + "/social.immigration-target.v1/social.immigration-executor.v1";
            var descriptor = new SyncCommandDescriptor(
                handlerId, schemaId, "native.2025.759664/" + handlerId);
            var binding = new SyncHandlerBinding<TPayload, ResolvedEntityTarget>(
                AuthorityPolicy.AnyReadyPeer,
                new SyncPayloadBinding<TPayload>(new SyncCodecBinding<TPayload>(
                    "social.command.canonical-json.v1/" + typeof(TPayload).Name,
                    new SocialCommandCodec<TPayload>())),
                new SyncExecutionBinding<TPayload, ResolvedEntityTarget>(
                    new SyncTargetBinding<TPayload, ResolvedEntityTarget>(
                        "social.immigration-target.v1/" + typeof(TPayload).Name,
                        new Resolver<TPayload>(_targets)),
                    new SyncExecutorBinding<TPayload, ResolvedEntityTarget>(
                        "social.immigration-executor.v1/" + typeof(TPayload).Name,
                        new NativeMutationCommandExecutor<TPayload, ResolvedEntityTarget>(_gate, executor))));
            builder.Add(new SyncRegistration<TPayload, ResolvedEntityTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), CommandScope.Building),
                descriptor,
                binding));
        }

        private sealed class Resolver<TPayload> : ISyncTargetResolver<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly IImmigrationTargetPort _targets;
            internal Resolver(IImmigrationTargetPort targets) => _targets = targets;
            public bool TryResolve(TPayload payload, SyncTargetId target,
                out ResolvedEntityTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                ImmigrantOfferIdentity offer = payload switch
                {
                    ImmigrantSelectionCommit selection => selection.Offer,
                    ImmigrantOfferCommit generated => generated.Identity,
                    _ => throw new InvalidOperationException("Unsupported immigration payload.")
                };
                if (!offer.PrintingPodTarget.Equals(target))
                {
                    resolvedTarget = null;
                    failure = TargetResolutionFailure.RevisionMismatch;
                    return false;
                }
                return _targets.TryResolvePrintingPod(offer, out resolvedTarget, out failure);
            }
        }

        private sealed class Executor<TPayload> : ITypedCommandExecutor<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly Action<TPayload, ResolvedEntityTarget> _apply;
            internal Executor(Action<TPayload, ResolvedEntityTarget> apply) => _apply = apply;
            public CommandExecutionResult Execute(TPayload payload, ResolvedEntityTarget target,
                CommandExecutionContext context)
            {
                _apply(payload, target);
                return CommandExecutionResult.Success;
            }
        }
    }
}
