using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class DlcExecutionCatalog
    {
        private readonly IDlcTargetPort _targets;
        private readonly NativeMutationGate _gate;
        private readonly IDlcNativePorts _native;

        public DlcExecutionCatalog(
            IDlcTargetPort targets,
            NativeMutationGate gate,
            IDlcNativePorts native)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            _native = native ?? throw new ArgumentNullException(nameof(native));
        }

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add(builder, DlcContractIds.BionicAssignmentCommit, 2301, "dlc.bionic-assignment.execute.v1",
                new Executor<BionicAssignmentCommit>(ApplyBionic));
            Add(builder, DlcContractIds.RemoteWorkerDockCommit, 2302, "dlc.remote-worker-dock.execute.v1",
                new Executor<RemoteWorkerDockCommit>(ApplyDock));
            Add(builder, DlcContractIds.PoiTechCommit, 2303, "dlc.poi-tech.execute.v1",
                new Executor<PoiTechCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.GeothermalCommit, 2304, "dlc.geothermal.execute.v1",
                new Executor<GeothermalControllerCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.FossilMarkerCommit, 2305, "dlc.fossil-marker.execute.v1",
                new Executor<FossilMarkerCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.CryoTankActivationCommit, 2306, "dlc.cryo-tank-activation.execute.v1",
                new Executor<CryoTankActivationCommit>((p, t) => _native.Activate(p, t)));
            Add(builder, DlcContractIds.ParticleDirectionCommit, 2307, "dlc.particle-direction.execute.v1",
                new Executor<ParticleDirectionCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.RocketSettingsCommit, 2308, "dlc.rocket-settings.execute.v1",
                new Executor<RocketSettingsCommit>(ApplyRocket));
            Add(builder, DlcContractIds.ClusterLocationFilterCommit, 2309, "dlc.cluster-location-filter.execute.v1",
                new Executor<ClusterLocationFilterCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.SetLockerCommit, 2310, "dlc.set-locker.execute.v1",
                new Executor<SetLockerCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.StudyableCommit, 2311, "dlc.studyable.execute.v1",
                new Executor<StudyableCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.TemporalTearCommit, 2312, "dlc.temporal-tear.execute.v1",
                new Executor<TemporalTearCommit>((p, t) => _native.Open(p, t)));
            Add(builder, DlcContractIds.MinnowDeliveryCommit, 2313, "dlc.minnow-delivery.execute.v1",
                new Executor<MinnowDeliveryCommit>((p, t) => _native.Apply(p, t)));
            Add(builder, DlcContractIds.MinnowDiscoverCommit, 2314, "dlc.minnow-discover.execute.v1",
                new Executor<MinnowDiscoverCommit>((p, t) => _native.Apply(p, t)),
                AuthorityPolicy.HostOnly);
        }

        private void ApplyBionic(BionicAssignmentCommit commit, ResolvedEntityTarget upgrade)
        {
            ResolvedEntityTarget expected = ResolveOptional(commit.ExpectedAssigneeTarget);
            ResolvedEntityTarget desired = ResolveOptional(commit.DesiredAssigneeTarget);
            _native.Apply(commit, upgrade, expected, desired);
        }

        private void ApplyDock(RemoteWorkerDockCommit commit, ResolvedEntityTarget terminal)
        {
            ResolvedEntityTarget expected = ResolveOptional(commit.ExpectedDockTarget);
            ResolvedEntityTarget desired = ResolveOptional(commit.DesiredDockTarget);
            _native.Apply(commit, terminal, expected, desired);
        }

        private void ApplyRocket(RocketSettingsCommit commit, ResolvedEntityTarget target)
            => _native.Apply(commit, target, ResolveOptional(commit.Settings.PadTarget));

        private ResolvedEntityTarget ResolveOptional(SyncTargetId target)
        {
            if (target == null) return null;
            if (_targets.TryResolve(target, out ResolvedEntityTarget resolved,
                out TargetResolutionFailure failure))
                return resolved;
            throw new InvalidOperationException("DLC related target resolution failed: " + failure);
        }

        private void Add<TPayload>(SyncRegistryBuilder builder, RegistryId id, int kind,
            string handlerId,
            ITypedCommandExecutor<TPayload, ResolvedEntityTarget> executor,
            AuthorityPolicy authorityPolicy = AuthorityPolicy.AnyReadyPeer)
            where TPayload : ICommandPayload
        {
            string schemaId = "dlc.command.canonical-json.v1/" + typeof(TPayload).Name
                + "/dlc.target.v1/dlc.executor.v1";
            var descriptor = new SyncCommandDescriptor(
                handlerId, schemaId, "native.2025.759664/" + handlerId);
            var binding = new SyncHandlerBinding<TPayload, ResolvedEntityTarget>(
                authorityPolicy,
                new SyncPayloadBinding<TPayload>(new SyncCodecBinding<TPayload>(
                    "dlc.command.canonical-json.v1/" + typeof(TPayload).Name,
                    new DlcCommandCodec<TPayload>())),
                new SyncExecutionBinding<TPayload, ResolvedEntityTarget>(
                    new SyncTargetBinding<TPayload, ResolvedEntityTarget>(
                        "dlc.target.v1/" + typeof(TPayload).Name,
                        new Resolver<TPayload>(_targets)),
                    new SyncExecutorBinding<TPayload, ResolvedEntityTarget>(
                        "dlc.executor.v1/" + typeof(TPayload).Name,
                        new NativeMutationCommandExecutor<TPayload, ResolvedEntityTarget>(_gate, executor))));
            builder.Add(new SyncRegistration<TPayload, ResolvedEntityTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), CommandScope.Entity),
                descriptor,
                binding));
        }

        private sealed class Resolver<TPayload> : ISyncTargetResolver<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly IDlcTargetPort _targets;
            internal Resolver(IDlcTargetPort targets) => _targets = targets;
            public bool TryResolve(TPayload payload, SyncTargetId target,
                out ResolvedEntityTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                SyncTargetId payloadTarget = payload switch
                {
                    BionicAssignmentCommit value => value.UpgradeTarget,
                    RemoteWorkerDockCommit value => value.TerminalTarget,
                    PoiTechCommit value => value.Target,
                    GeothermalControllerCommit value => value.Target,
                    FossilMarkerCommit value => value.Target,
                    CryoTankActivationCommit value => value.Target,
                    ParticleDirectionCommit value => value.Target,
                    RocketSettingsCommit value => value.Target,
                    ClusterLocationFilterCommit value => value.Target,
                    SetLockerCommit value => value.Target,
                    StudyableCommit value => value.Target,
                    TemporalTearCommit value => value.OpenerTarget,
                    MinnowDeliveryCommit value => value.Target,
                    MinnowDiscoverCommit value => value.Target,
                    _ => throw new InvalidOperationException("Unsupported DLC payload.")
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
