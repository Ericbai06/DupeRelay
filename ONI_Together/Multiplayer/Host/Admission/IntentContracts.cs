using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Admission
{
    public sealed class TrustedProposalIdentity
    {
        public LogicalPeerId SourcePeer { get; }
        public ConnectionBinding Binding { get; }

        public TrustedProposalIdentity(
            LogicalPeerId sourcePeer,
            ConnectionBinding binding)
        {
            SourcePeer = sourcePeer ?? throw new ArgumentNullException(nameof(sourcePeer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
        }
    }

    public sealed class TrustedProposalIngress
    {
        public TrustedProposalIdentity Identity { get; }
        public ClientIntent Intent { get; }

        public TrustedProposalIngress(
            TrustedProposalIdentity identity,
            ClientIntent intent)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Intent = intent ?? throw new ArgumentNullException(nameof(intent));
        }
    }

    public sealed class HostPlanningSnapshot
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CurrentTick { get; }
        public bool IsTerminal { get; }

        internal HostPlanningSnapshot(
            CanonicalEpochGeneration generation,
            long currentTick,
            bool isTerminal)
        {
            CanonicalGeneration = generation;
            CurrentTick = currentTick;
            IsTerminal = isTerminal;
        }
    }

    public interface ITrustedProposalValidator
    {
        CommandRejection Validate(
            TrustedProposalIngress ingress,
            IProposalRegistration registration,
            HostPlanningSnapshot authority);

        CommandRejection ValidatePlannedCommand(
            TrustedProposalIngress ingress,
            IProposalRegistration proposalRegistration,
            ISyncRegistration executionRegistration,
            PreparedCommand command,
            HostPlanningSnapshot authority);
    }

    public sealed class PreparedCommand
    {
        public RegistryId ExecutionRegistrationId { get; }
        public SyncTargetId Target { get; }
        public ICommandPayload Payload { get; }

        public PreparedCommand(
            RegistryId executionRegistrationId,
            SyncTargetId target,
            ICommandPayload payload)
        {
            ExecutionRegistrationId = executionRegistrationId
                ?? throw new ArgumentNullException(nameof(executionRegistrationId));
            Target = target ?? throw new ArgumentNullException(nameof(target));
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
        }
    }

    public sealed class HostCommandPlan
    {
        private readonly PreparedCommand[] _commands;
        public IReadOnlyList<PreparedCommand> Commands => Array.AsReadOnly(_commands);

        public HostCommandPlan(IEnumerable<PreparedCommand> commands)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            _commands = new List<PreparedCommand>(commands).ToArray();
            if (_commands.Length == 0 || Array.Exists(_commands, command => command == null))
                throw new ArgumentException("A host command plan requires non-null ordered commands.", nameof(commands));
        }
    }

    public interface IHostCommandPlanner<TProposal> where TProposal : ICommandProposal
    {
        HostCommandPlan Plan(
            TrustedProposalIngress ingress,
            TProposal proposal,
            HostPlanningSnapshot snapshot,
            IAuthorityPlanReservationCollector reservations);
    }
}
