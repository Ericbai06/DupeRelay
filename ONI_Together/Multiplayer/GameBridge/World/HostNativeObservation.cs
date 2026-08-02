using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public enum HostNativeObservationStatus
    {
        Accepted = 1,
        Duplicate = 2,
        Rejected = 3
    }

    public sealed class HostNativeObservationOutcome
    {
        public HostNativeObservationStatus Status { get; }
        public string Detail { get; }
        public bool IsAccepted => Status is HostNativeObservationStatus.Accepted
            or HostNativeObservationStatus.Duplicate;

        public HostNativeObservationOutcome(
            HostNativeObservationStatus status,
            string detail)
        {
            if (!Enum.IsDefined(typeof(HostNativeObservationStatus), status))
                throw new ArgumentOutOfRangeException(nameof(status));
            if (status == HostNativeObservationStatus.Rejected
                && string.IsNullOrWhiteSpace(detail))
                throw new ArgumentException("A rejected observation requires a reason.", nameof(detail));
            Status = status;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class HostNativeAuthorityProof
    {
        public long CanonicalGeneration { get; }
        public long Tick { get; }
        public ulong AuthoritySequence { get; }
        public string AuthorityBindingFingerprint { get; }

        public HostNativeAuthorityProof(
            long canonicalGeneration,
            long tick,
            ulong authoritySequence,
            string authorityBindingFingerprint)
        {
            if (canonicalGeneration <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (authoritySequence == 0)
                throw new ArgumentOutOfRangeException(nameof(authoritySequence));
            if (string.IsNullOrWhiteSpace(authorityBindingFingerprint))
                throw new ArgumentException("Authority binding fingerprint is required.", nameof(authorityBindingFingerprint));
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            AuthoritySequence = authoritySequence;
            AuthorityBindingFingerprint = authorityBindingFingerprint;
        }
    }

    public abstract class HostNativeObservation
    {
        public HostNativeAuthorityProof AuthorityProof { get; }
        public HostCausalTicket CausalTicket { get; }
        public RandomStreamId RandomStream { get; }
        public HostNativeLocalCorrelation Correlation { get; }

        protected HostNativeObservation(
            HostNativeAuthorityProof authorityProof,
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            HostNativeLocalCorrelation correlation)
        {
            AuthorityProof = authorityProof ?? throw new ArgumentNullException(nameof(authorityProof));
            CausalTicket = causalTicket ?? throw new ArgumentNullException(nameof(causalTicket));
            RandomStream = randomStream ?? throw new ArgumentNullException(nameof(randomStream));
            Correlation = correlation ?? throw new ArgumentNullException(nameof(correlation));
            if (authorityProof.CanonicalGeneration != causalTicket.Generation
                || authorityProof.Tick != causalTicket.Tick
                || authorityProof.AuthoritySequence != causalTicket.Sequence)
                throw new ArgumentException("Native authority proof and causal ticket do not match.");
        }
    }

    public sealed class HostNativeSpawnObservation : HostNativeObservation
    {
        public EntityLifecycleCommand Command { get; }

        public HostNativeSpawnObservation(
            HostNativeAuthorityProof authorityProof,
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            HostNativeLocalCorrelation correlation,
            EntityLifecycleCommand command)
            : base(authorityProof, causalTicket, randomStream, correlation)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
            if (command.Operation != EntityLifecycleOperation.Create
                || command.Identity.Descriptor.Family
                    != EntityFamily.ElementResource)
            {
                throw new ArgumentException(
                    "Only element-resource lifecycle Create is admitted.",
                    nameof(command));
            }
        }
    }

    public sealed class HostNativeIncubationObservation : HostNativeObservation
    {
        public IncubationTransitionCommit Commit { get; }

        public HostNativeIncubationObservation(
            HostNativeAuthorityProof authorityProof,
            HostNativeLocalCorrelation correlation,
            IncubationTransitionCommit commit)
            : base(
                authorityProof,
                commit?.CausalTicket,
                commit?.RandomStream,
                correlation)
        {
            Commit = commit ?? throw new ArgumentNullException(nameof(commit));
        }
    }

    public sealed class HostNativePreparedCommand
    {
        public PreparedCommand Command { get; }
        public HostCausalTicket CausalTicket { get; }
        public RandomStreamId RandomStream { get; }
        public HostNativeAuthorityProof AuthorityProof { get; }
        public HostNativeLocalCorrelation Correlation { get; }

        public HostNativePreparedCommand(
            PreparedCommand command,
            HostCausalTicket causalTicket,
            RandomStreamId randomStream,
            HostNativeAuthorityProof authorityProof,
            HostNativeLocalCorrelation correlation)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
            CausalTicket = causalTicket ?? throw new ArgumentNullException(nameof(causalTicket));
            RandomStream = randomStream ?? throw new ArgumentNullException(nameof(randomStream));
            AuthorityProof = authorityProof ?? throw new ArgumentNullException(nameof(authorityProof));
            Correlation = correlation ?? throw new ArgumentNullException(nameof(correlation));
        }
    }

    public interface IHostNativeAuthorityProofValidator
    {
        bool IsCurrentHostAuthority(HostNativeAuthorityProof proof);
    }

    public interface IHostNativeObservationPort
    {
        HostNativeObservationOutcome Observe(HostNativeObservation observation);
    }

    public interface IHostNativeAuthorityAdmissionPort
    {
        HostNativeObservationOutcome Admit(HostNativePreparedCommand command);
    }

    public sealed class HostNativeObservationPort : IHostNativeObservationPort
    {
        private readonly IHostNativeAuthorityProofValidator _proofs;
        private readonly IHostNativeAuthorityAdmissionPort _admission;

        public HostNativeObservationPort(
            IHostNativeAuthorityProofValidator proofs,
            IHostNativeAuthorityAdmissionPort admission)
        {
            _proofs = proofs ?? throw new ArgumentNullException(nameof(proofs));
            _admission = admission ?? throw new ArgumentNullException(nameof(admission));
        }

        public HostNativeObservationOutcome Observe(HostNativeObservation observation)
        {
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            if (!_proofs.IsCurrentHostAuthority(observation.AuthorityProof))
                return new HostNativeObservationOutcome(
                    HostNativeObservationStatus.Rejected,
                    "Native observation is not bound to the current host authority proof.");

            PreparedCommand prepared = observation switch
            {
                HostNativeSpawnObservation spawn => PrepareSpawn(spawn.Command),
                HostNativeIncubationObservation incubation => new PreparedCommand(
                    WorldContractIds.IncubationTransitionCommit,
                    incubation.Commit.IncubatorTarget,
                    incubation.Commit),
                _ => throw new ArgumentOutOfRangeException(nameof(observation))
            };
            return _admission.Admit(new HostNativePreparedCommand(
                prepared,
                observation.CausalTicket,
                observation.RandomStream,
                observation.AuthorityProof,
                observation.Correlation));
        }

        private static PreparedCommand PrepareSpawn(EntityLifecycleCommand command)
        {
            if (command.Identity.Descriptor.Family != EntityFamily.ElementResource)
                throw new InvalidOperationException("Native ore reservation is not an element-resource identity.");
            return new PreparedCommand(
                EntityLifecycleContractIds.Command,
                command.Identity.ToTarget(),
                command);
        }
    }

}
