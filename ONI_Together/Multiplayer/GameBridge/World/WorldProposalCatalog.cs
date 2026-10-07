using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class WorldProposalCatalog
    {
        public void Register(ProposalRegistryBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));
            builder.Add(Create<AssignmentProposal>(
                WorldContractIds.AssignmentProposal,
                CommandScope.Entity,
                WorldContractIds.AssignmentCommit));
            builder.Add(Create<BuildingConfigurationProposal>(
                WorldContractIds.BuildingConfigProposal,
                CommandScope.Building,
                WorldContractIds.BuildingConfigCommit));
            builder.Add(Create<EntityNameProposal>(
                WorldContractIds.EntityNameProposal,
                CommandScope.Entity,
                WorldContractIds.EntityNameCommit));
            builder.Add(Create<ResearchProposal>(
                WorldContractIds.ResearchProposal,
                CommandScope.Global,
                WorldContractIds.ResearchCommit));
            builder.Add(Create<RedAlertProposal>(
                WorldContractIds.RedAlertProposal,
                CommandScope.World,
                WorldContractIds.RedAlertCommit));
            builder.Add(Create<GameplaySpeedProposal>(
                WorldContractIds.GameplaySpeedProposal,
                CommandScope.Global,
                WorldContractIds.GameplaySpeedCommit));
        }

        private static IProposalRegistration Create<TProposal>(
            ProposalRegistryId proposalId,
            CommandScope scope,
            RegistryId output)
            where TProposal : ICommandProposal
            => new ProposalRegistration<TProposal>(
                proposalId,
                scope,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<TProposal>(
                    "world.canonical-json.v" + WorldCanonicalValueWire.SchemaVersionFor<TProposal>()
                        + "/" + typeof(TProposal).Name,
                    WorldCanonicalValueWire.SchemaVersionFor<TProposal>(),
                    WorldCanonicalValueWire.MaximumBytes,
                    new WorldProposalCodec<TProposal>()),
                new[] { output });
    }
}
