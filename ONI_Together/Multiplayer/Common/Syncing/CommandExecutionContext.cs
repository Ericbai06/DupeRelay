using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public sealed class CommandExecutionContext
    {
        public ONIScheduledCommand Command { get; }
        public long Tick => Command.Tick;
        public long Sequence => Command.Sequence;
        public LogicalPeerId SourcePeer => Command.SourcePeer;
        public ICommandRandomScope Random { get; }
        public RandomStreamId RandomStreamId => Random.StreamId;
        public CommandExecutionMode Mode { get; }

        public CommandExecutionContext(
            ONIScheduledCommand command,
            ICommandRandomScope random,
            CommandExecutionMode mode)
        {
            if (!Enum.IsDefined(typeof(CommandExecutionMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));

            Command = command ?? throw new ArgumentNullException(nameof(command));
            Random = random ?? throw new ArgumentNullException(nameof(random));
            Mode = mode;
        }
    }
}
