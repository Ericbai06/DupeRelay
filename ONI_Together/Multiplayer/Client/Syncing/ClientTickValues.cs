using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientArmedTick
    {
        public TickStartFrame Start { get; }
        public JournalPrefixCommitment StartCommitment { get; }
        public CommandExecutionMode ExecutionMode { get; }

        internal ClientArmedTick(
            TickStartFrame start,
            JournalPrefixCommitment startCommitment,
            CommandExecutionMode executionMode)
        {
            Start = start;
            StartCommitment = startCommitment;
            ExecutionMode = executionMode;
        }
    }

    public sealed class ClientMatchedTick
    {
        public ClientArmedTick Armed { get; }
        public TickCompletionFrame Completion { get; }
        public JournalPrefixCommitment CompletionCommitment { get; }
        public ImmutableDigest LocalStateHash { get; }

        internal ClientMatchedTick(
            ClientArmedTick armed,
            ReceivedAuthorityFrame completion,
            ImmutableDigest localStateHash)
        {
            Armed = armed;
            Completion = completion.TickCompletion;
            CompletionCommitment = Completion.RequiredJournalCommitment;
            LocalStateHash = localStateHash;
        }
    }
}
