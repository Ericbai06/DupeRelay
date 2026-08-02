using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ReceivedAuthorityFrame
    {
        public AuthorityFrame Frame { get; }
        public ONIScheduledCommand Command { get; }
        public TickStartFrame TickStart { get; }
        public TickCompletionFrame TickCompletion { get; }
        public bool IsCommand => Command != null;
        public bool IsTickStart => TickStart != null;
        public bool IsTickCompletion => TickCompletion != null;

        private ReceivedAuthorityFrame(AuthorityFrame frame, ONIScheduledCommand command)
        {
            Frame = frame;
            Command = command;
        }

        private ReceivedAuthorityFrame(AuthorityFrame frame, TickStartFrame tickStart)
        {
            Frame = frame;
            TickStart = tickStart;
        }

        private ReceivedAuthorityFrame(
            AuthorityFrame frame,
            TickStartFrame tickStart,
            ONIScheduledCommand command)
        {
            Frame = frame;
            TickStart = tickStart;
            Command = command;
        }

        private ReceivedAuthorityFrame(AuthorityFrame frame, TickCompletionFrame tickCompletion)
        {
            Frame = frame;
            TickCompletion = tickCompletion;
        }

        public static ReceivedAuthorityFrame FromCommand(
            AuthorityFrame frame,
            ONIScheduledCommand command)
        {
            RequireFrame(frame, AuthorityFrameKind.Command);
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (command.CanonicalGeneration != frame.CanonicalGeneration)
                throw new ArgumentException("Command generation must match its authority frame.", nameof(command));
            return new ReceivedAuthorityFrame(frame, command);
        }

        public static ReceivedAuthorityFrame FromTickStart(
            AuthorityFrame frame,
            TickStartFrame tickStart)
        {
            RequireFrame(frame, AuthorityFrameKind.TickStart);
            RequireGeneration(frame, tickStart?.CanonicalGeneration, nameof(tickStart));
            return new ReceivedAuthorityFrame(frame, tickStart);
        }

        public static ReceivedAuthorityFrame FromTickCompletion(
            AuthorityFrame frame,
            TickCompletionFrame tickCompletion)
        {
            RequireFrame(frame, AuthorityFrameKind.TickCompletion);
            RequireGeneration(frame, tickCompletion?.CanonicalGeneration, nameof(tickCompletion));
            return new ReceivedAuthorityFrame(frame, tickCompletion);
        }

        public static ReceivedAuthorityFrame FromExecutableTickStart(
            AuthorityFrame frame,
            TickStartFrame tickStart,
            ONIScheduledCommand command)
        {
            RequireFrame(frame, AuthorityFrameKind.TickStart);
            RequireGeneration(frame, tickStart?.CanonicalGeneration, nameof(tickStart));
            if (command == null
                || command.CanonicalGeneration != frame.CanonicalGeneration
                || command.Tick != tickStart.Tick
                || command.Sequence != tickStart.ExecutableThroughSequence)
                throw new ArgumentException(
                    "Executable tick-start command must match its exact frontier.",
                    nameof(command));
            return new ReceivedAuthorityFrame(frame, tickStart, command);
        }

        internal bool HasSameDecodedValue(ReceivedAuthorityFrame other)
        {
            if (other == null || Frame.Kind != other.Frame.Kind)
                return false;
            if (IsCommand && !IsTickStart)
                return CommandsEqual(Command, other.Command);
            return IsTickStart
                ? TickStartsEqual(TickStart, other.TickStart)
                    && ((Command == null && other.Command == null)
                        || (Command != null && other.Command != null
                            && CommandsEqual(Command, other.Command)))
                : TickCompletionsEqual(TickCompletion, other.TickCompletion);
        }

        private static void RequireFrame(AuthorityFrame frame, AuthorityFrameKind kind)
        {
            if (frame == null)
                throw new ArgumentNullException(nameof(frame));
            if (frame.Kind != kind)
                throw new ArgumentException("Authority frame kind does not match the decoded value.", nameof(frame));
        }

        private static void RequireGeneration(
            AuthorityFrame frame,
            CanonicalEpochGeneration? decodedGeneration,
            string parameterName)
        {
            if (!decodedGeneration.HasValue)
                throw new ArgumentNullException(parameterName);
            if (decodedGeneration.Value != frame.CanonicalGeneration)
                throw new ArgumentException("Decoded generation must match its authority frame.", parameterName);
        }

        private static bool CommandsEqual(ONIScheduledCommand left, ONIScheduledCommand right)
        {
            return left.ProtocolVersion == right.ProtocolVersion
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.Tick == right.Tick
                && left.Sequence == right.Sequence
                && left.Kind == right.Kind
                && left.Scope == right.Scope
                && left.Target.Equals(right.Target)
                && left.SourcePeer.Equals(right.SourcePeer)
                && left.CausalKey == right.CausalKey
                && left.Payload.Equals(right.Payload)
                && left.RegistryId.Equals(right.RegistryId);
        }

        private static bool TickStartsEqual(TickStartFrame left, TickStartFrame right)
        {
            return left.CanonicalGeneration == right.CanonicalGeneration
                && left.Tick == right.Tick
                && left.ExecutableThroughSequence == right.ExecutableThroughSequence
                && left.SchedulerVersion == right.SchedulerVersion
                && left.RandomAlgorithmVersion == right.RandomAlgorithmVersion
                && left.NativeStepPlan.Equals(right.NativeStepPlan);
        }

        private static bool TickCompletionsEqual(
            TickCompletionFrame left,
            TickCompletionFrame right)
        {
            return left.CanonicalGeneration == right.CanonicalGeneration
                && left.Tick == right.Tick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && JournalReceiveCursor.CommitmentsEqual(
                    left.RequiredJournalCommitment,
                    right.RequiredJournalCommitment)
                && left.SchedulerVersion == right.SchedulerVersion
                && left.RandomAlgorithmVersion == right.RandomAlgorithmVersion;
        }
    }
}
