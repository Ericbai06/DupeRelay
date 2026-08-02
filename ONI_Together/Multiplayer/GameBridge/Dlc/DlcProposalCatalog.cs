using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class DlcProposalCatalog
    {
        public void Register(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<BionicAssignmentProposal>(builder, DlcContractIds.BionicAssignmentProposal, DlcContractIds.BionicAssignmentCommit);
            Add<RemoteWorkerDockProposal>(builder, DlcContractIds.RemoteWorkerDockProposal, DlcContractIds.RemoteWorkerDockCommit);
            Add<PoiTechProposal>(builder, DlcContractIds.PoiTechProposal, DlcContractIds.PoiTechCommit);
            Add<GeothermalProposal>(builder, DlcContractIds.GeothermalProposal, DlcContractIds.GeothermalCommit);
            Add<FossilMarkerProposal>(builder, DlcContractIds.FossilMarkerProposal, DlcContractIds.FossilMarkerCommit);
            Add<CryoTankActivationProposal>(builder, DlcContractIds.CryoTankActivationProposal, DlcContractIds.CryoTankActivationCommit);
            Add<ParticleDirectionProposal>(builder, DlcContractIds.ParticleDirectionProposal, DlcContractIds.ParticleDirectionCommit);
            Add<RocketSettingsProposal>(builder, DlcContractIds.RocketSettingsProposal, DlcContractIds.RocketSettingsCommit);
            Add<ClusterLocationFilterProposal>(builder, DlcContractIds.ClusterLocationFilterProposal, DlcContractIds.ClusterLocationFilterCommit);
            Add<SetLockerProposal>(builder, DlcContractIds.SetLockerProposal, DlcContractIds.SetLockerCommit);
            Add<StudyableProposal>(builder, DlcContractIds.StudyableProposal, DlcContractIds.StudyableCommit);
            Add<TemporalTearProposal>(builder, DlcContractIds.TemporalTearProposal, DlcContractIds.TemporalTearCommit);
            Add<MinnowDeliveryProposal>(builder, DlcContractIds.MinnowDeliveryProposal, DlcContractIds.MinnowDeliveryCommit);
        }

        private static void Add<TProposal>(
            ProposalRegistryBuilder builder,
            ProposalRegistryId proposalId,
            RegistryId commitId)
            where TProposal : ICommandProposal
            => builder.Add(new ProposalRegistration<TProposal>(
                proposalId,
                CommandScope.Entity,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<TProposal>(
                    "dlc.canonical-json.v1/" + typeof(TProposal).Name,
                    DlcCanonicalValueWire.SchemaVersion,
                    DlcCanonicalValueWire.MaximumBytes,
                    new DlcProposalCodec<TProposal>()),
                new[] { commitId }));
    }
}
