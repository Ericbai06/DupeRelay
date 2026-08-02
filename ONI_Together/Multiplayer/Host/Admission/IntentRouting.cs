using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Admission
{
    internal sealed class ProposalRouter
    {
        private readonly ProposalRegistry _registry;

        internal ProposalRouter(ProposalRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        internal bool TryRoute(
            ProposalRegistryId proposalId,
            out IProposalRegistration registration,
            out CommandRejection rejection)
        {
            if (!_registry.TryGet(proposalId, out registration))
            {
                rejection = new CommandRejection(CommandRejectionCode.UnknownRegistration,
                    "Proposal id is absent from the frozen proposal registry.");
                return false;
            }
            rejection = null;
            return true;
        }
    }
}
