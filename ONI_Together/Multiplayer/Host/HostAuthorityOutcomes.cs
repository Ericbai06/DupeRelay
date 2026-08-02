using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host
{
    public sealed class AuthorityProposalOutcome
    {
        public bool IsAccepted => Rejection == null;
        public IReadOnlyList<ONIScheduledCommand> Commands { get; }
        public IReadOnlyList<AuthorityFrame> Frames { get; }
        public CommandRejection Rejection { get; }

        private AuthorityProposalOutcome(
            IReadOnlyList<ONIScheduledCommand> commands,
            IReadOnlyList<AuthorityFrame> frames,
            CommandRejection rejection)
        {
            Commands = commands;
            Frames = frames;
            Rejection = rejection;
        }

        internal static AuthorityProposalOutcome Accepted(
            IReadOnlyList<ONIScheduledCommand> commands,
            IReadOnlyList<AuthorityFrame> frames)
            => new AuthorityProposalOutcome(commands, frames, null);
        internal static AuthorityProposalOutcome Rejected(CommandRejection rejection)
            => new AuthorityProposalOutcome(Array.Empty<ONIScheduledCommand>(), Array.Empty<AuthorityFrame>(), rejection);
    }

    public sealed class HostTickHandle
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        internal HostTickHandle(CanonicalEpochGeneration generation, long tick)
        {
            CanonicalGeneration = generation;
            Tick = tick;
        }
    }

    public sealed class HostTickBeginOutcome
    {
        public HostTickHandle Handle { get; }
        public TickStartFrame Start { get; }
        public AuthorityFrame StartAuthorityFrame { get; }

        internal HostTickBeginOutcome(
            HostTickHandle handle,
            TickStartFrame start,
            AuthorityFrame startAuthorityFrame)
        {
            Handle = handle;
            Start = start;
            StartAuthorityFrame = startAuthorityFrame;
        }
    }

    public sealed class HostTickCompletionOutcome
    {
        public TickCompletionFrame Completion { get; }
        public AuthorityFrame CompletionAuthorityFrame { get; }
        public AppliedSimulationReceipt HostAppliedReceipt { get; }

        internal HostTickCompletionOutcome(
            TickCompletionFrame completion,
            AuthorityFrame completionAuthorityFrame,
            AppliedSimulationReceipt hostAppliedReceipt)
        {
            Completion = completion;
            CompletionAuthorityFrame = completionAuthorityFrame;
            HostAppliedReceipt = hostAppliedReceipt;
        }
    }

    public enum HostTickAbortCode
    {
        NativePhaseFailed = 1,
        TypedExecutionFailed = 2,
        StateHashFailed = 3
    }

    public sealed class HostTickAbort
    {
        public HostTickAbortCode Code { get; }
        public string Detail { get; }
        public HostTickAbort(HostTickAbortCode code, string detail)
        {
            if (!Enum.IsDefined(typeof(HostTickAbortCode), code)) throw new ArgumentOutOfRangeException(nameof(code));
            if (string.IsNullOrWhiteSpace(detail)) throw new ArgumentException("Tick abort detail is required.", nameof(detail));
            Code = code;
            Detail = detail;
        }
    }
}
