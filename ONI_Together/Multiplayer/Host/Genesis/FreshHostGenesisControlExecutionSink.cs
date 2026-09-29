using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Host.Genesis
{
    internal sealed class FreshHostGenesisControlExecutionSink
        : ICanonicalControlExecutionSink
    {
        private readonly object _gate = new object();
        private readonly CanonicalCutIdentity _expected;
        private FreshHostGenesisControlExecutionReceipt _receipt;

        internal FreshHostGenesisControlExecutionSink(
            FreshHostGenesisOrigin origin)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            _expected = new CanonicalCutIdentity(
                origin.SnapshotId,
                origin.CanonicalGeneration,
                origin.CutTick,
                checked(
                    origin.InitialJournalCommitment
                        .LastPublishedCommandSequence + 1),
                checked(origin.InitialJournalCommitment.FrameOrdinal + 1),
                ProtocolCompatibility.Current,
                origin.GameBuildId);
        }

        public CommandExecutionResult ExecuteCut(
            CanonicalCutPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
            {
                if (!MatchesOrigin(payload, context))
                    return CommandExecutionResult.Failure(
                        "Fresh genesis ControlCut conflicts with its opaque origin.");
                CommandExecutionResult result = CommandExecutionResult.Success;
                _receipt = new FreshHostGenesisControlExecutionReceipt(
                    _expected,
                    new CanonicalControlExecutionIdentity(
                        context.Command.CanonicalGeneration,
                        context.Command.Tick,
                        context.Command.Sequence,
                        context.Command.Kind),
                    result);
                return result;
            }
        }

        internal FreshHostGenesisControlExecutionReceipt CaptureReceipt()
        {
            lock (_gate)
                return _receipt;
        }

        public CommandExecutionResult ExecuteRestore(
            CanonicalRestorePayload payload,
            CommandExecutionContext context)
            => CommandExecutionResult.Failure(
                "Fresh genesis cannot execute ControlRestore.");

        /// <summary>
        /// A join point can never be part of genesis: it re-points a running
        /// session at an artifact cut from a world that already exists, and at
        /// genesis there is no such session to re-point.
        /// </summary>
        public CommandExecutionResult ExecuteJoinPoint(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context)
            => CommandExecutionResult.Failure(
                "Fresh genesis cannot execute ControlJoinPoint.");

        private bool MatchesOrigin(
            CanonicalCutPayload payload,
            CommandExecutionContext context)
        {
            ONIScheduledCommand command = context?.Command;
            return _receipt == null
                && context != null
                && context.Mode == CommandExecutionMode.Live
                && payload?.Cut != null
                && payload.Cut.Equals(_expected)
                && MatchesCommand(command);
        }

        private bool MatchesCommand(ONIScheduledCommand command)
            => command != null
                && MatchesCommandIdentity(command)
                && MatchesCommandRoute(command);

        private bool MatchesCommandIdentity(ONIScheduledCommand command)
            => command.ProtocolVersion == ProtocolCompatibility.Current
                && command.CanonicalGeneration == _expected.CanonicalGeneration
                && command.Tick == _expected.CutTick
                && command.Sequence == _expected.CutSequence
                && string.Equals(
                    command.CausalKey,
                    "fresh-genesis/control-cut/" + _expected.SnapshotId,
                    StringComparison.Ordinal);

        private static bool MatchesCommandRoute(ONIScheduledCommand command)
            => command.Kind == CommandKind.ControlCut
                && command.Scope == CommandScope.Global
                && command.Target.Equals(SyncTargetId.Global())
                && command.SourcePeer.Equals(LogicalPeerId.HostSystem)
                && command.RegistryId.Equals(
                    ControlCommandContracts.CutRegistrationId);
    }

    internal sealed class FreshHostGenesisControlExecutionReceipt
    {
        internal CanonicalCutIdentity CutIdentity { get; }
        internal CanonicalControlExecutionIdentity ExecutionIdentity { get; }
        internal CommandExecutionResult Result { get; }

        internal FreshHostGenesisControlExecutionReceipt(
            CanonicalCutIdentity cutIdentity,
            CanonicalControlExecutionIdentity executionIdentity,
            CommandExecutionResult result)
        {
            CutIdentity = cutIdentity ?? throw new ArgumentNullException(nameof(cutIdentity));
            ExecutionIdentity = executionIdentity
                ?? throw new ArgumentNullException(nameof(executionIdentity));
            Result = result ?? throw new ArgumentNullException(nameof(result));
        }
    }
}
