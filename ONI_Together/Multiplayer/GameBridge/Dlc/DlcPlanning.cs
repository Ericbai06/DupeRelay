using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public interface IDlcHostPlanner
    {
        BionicAssignmentCommit Plan(BionicAssignmentProposal proposal, IAuthorityPlanReservationCollector reservations);
        RemoteWorkerDockCommit Plan(RemoteWorkerDockProposal proposal, IAuthorityPlanReservationCollector reservations);
        PoiTechCommit Plan(PoiTechProposal proposal, IAuthorityPlanReservationCollector reservations);
        GeothermalControllerCommit Plan(GeothermalProposal proposal, IAuthorityPlanReservationCollector reservations);
        FossilMarkerCommit Plan(FossilMarkerProposal proposal, IAuthorityPlanReservationCollector reservations);
        CryoTankActivationCommit Plan(CryoTankActivationProposal proposal, IAuthorityPlanReservationCollector reservations);
        ParticleDirectionCommit Plan(ParticleDirectionProposal proposal, IAuthorityPlanReservationCollector reservations);
        RocketSettingsCommit Plan(RocketSettingsProposal proposal, IAuthorityPlanReservationCollector reservations);
        ClusterLocationFilterCommit Plan(ClusterLocationFilterProposal proposal, IAuthorityPlanReservationCollector reservations);
        SetLockerCommit Plan(SetLockerProposal proposal, IAuthorityPlanReservationCollector reservations);
        StudyableCommit Plan(StudyableProposal proposal, IAuthorityPlanReservationCollector reservations);
        TemporalTearCommit Plan(TemporalTearProposal proposal, IAuthorityPlanReservationCollector reservations);
        MinnowDeliveryCommit Plan(MinnowDeliveryProposal proposal, IAuthorityPlanReservationCollector reservations);
    }

    public sealed class DlcPlannerCatalog
    {
        private readonly IDlcHostPlanner _planner;
        public DlcPlannerCatalog(IDlcHostPlanner planner)
            => _planner = planner ?? throw new ArgumentNullException(nameof(planner));

        public void Register(HostCommandPlannerRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<BionicAssignmentProposal, BionicAssignmentCommit>(builder, DlcContractIds.BionicAssignmentProposal, DlcContractIds.BionicAssignmentCommit,
                p => p.UpgradeTarget, (p, r) => _planner.Plan(p, r));
            Add<RemoteWorkerDockProposal, RemoteWorkerDockCommit>(builder, DlcContractIds.RemoteWorkerDockProposal, DlcContractIds.RemoteWorkerDockCommit,
                p => p.TerminalTarget, (p, r) => _planner.Plan(p, r));
            Add<PoiTechProposal, PoiTechCommit>(builder, DlcContractIds.PoiTechProposal, DlcContractIds.PoiTechCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<GeothermalProposal, GeothermalControllerCommit>(builder, DlcContractIds.GeothermalProposal, DlcContractIds.GeothermalCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<FossilMarkerProposal, FossilMarkerCommit>(builder, DlcContractIds.FossilMarkerProposal, DlcContractIds.FossilMarkerCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<CryoTankActivationProposal, CryoTankActivationCommit>(builder, DlcContractIds.CryoTankActivationProposal, DlcContractIds.CryoTankActivationCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<ParticleDirectionProposal, ParticleDirectionCommit>(builder, DlcContractIds.ParticleDirectionProposal, DlcContractIds.ParticleDirectionCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<RocketSettingsProposal, RocketSettingsCommit>(builder, DlcContractIds.RocketSettingsProposal, DlcContractIds.RocketSettingsCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<ClusterLocationFilterProposal, ClusterLocationFilterCommit>(builder, DlcContractIds.ClusterLocationFilterProposal, DlcContractIds.ClusterLocationFilterCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<SetLockerProposal, SetLockerCommit>(builder, DlcContractIds.SetLockerProposal, DlcContractIds.SetLockerCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<StudyableProposal, StudyableCommit>(builder, DlcContractIds.StudyableProposal, DlcContractIds.StudyableCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
            Add<TemporalTearProposal, TemporalTearCommit>(builder, DlcContractIds.TemporalTearProposal, DlcContractIds.TemporalTearCommit,
                p => p.OpenerTarget, (p, r) => _planner.Plan(p, r));
            Add<MinnowDeliveryProposal, MinnowDeliveryCommit>(builder, DlcContractIds.MinnowDeliveryProposal, DlcContractIds.MinnowDeliveryCommit,
                p => p.Target, (p, r) => _planner.Plan(p, r));
        }

        private static void Add<TProposal, TCommit>(
            HostCommandPlannerRegistryBuilder builder,
            ProposalRegistryId proposalId,
            RegistryId commitId,
            Func<TProposal, SyncTargetId> target,
            Func<TProposal, IAuthorityPlanReservationCollector, TCommit> plan)
            where TProposal : ICommandProposal
            where TCommit : ICommandPayload
            => builder.Add(proposalId, new Planner<TProposal, TCommit>(commitId, target, plan));

        private sealed class Planner<TProposal, TCommit> : IHostCommandPlanner<TProposal>
            where TProposal : ICommandProposal
            where TCommit : ICommandPayload
        {
            private readonly RegistryId _commitId;
            private readonly Func<TProposal, SyncTargetId> _target;
            private readonly Func<TProposal, IAuthorityPlanReservationCollector, TCommit> _plan;
            internal Planner(RegistryId commitId, Func<TProposal, SyncTargetId> target,
                Func<TProposal, IAuthorityPlanReservationCollector, TCommit> plan)
            {
                _commitId = commitId;
                _target = target;
                _plan = plan;
            }

            public HostCommandPlan Plan(TrustedProposalIngress ingress, TProposal proposal,
                HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                if (ingress == null) throw new ArgumentNullException(nameof(ingress));
                if (proposal == null) throw new ArgumentNullException(nameof(proposal));
                if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
                if (reservations == null) throw new ArgumentNullException(nameof(reservations));
                return new HostCommandPlan(new[] { new PreparedCommand(
                    _commitId, _target(proposal), _plan(proposal, reservations)) });
            }
        }
    }
}
