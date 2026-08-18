using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// The only owner in the production root that creates and injects an
    /// <see cref="IClientAppliedCheckpointStore"/>. It is held for the life of
    /// the process, so the store outlives session and generation teardown; the
    /// store keeps its checkpoint in memory and never writes to disk, and there
    /// is no default and no no-op alternative.
    /// </summary>
    internal sealed class ProductionClientCheckpointStoreOwner
    {
        public IClientAppliedCheckpointStore Store { get; }

        internal ProductionClientCheckpointStoreOwner()
        {
            Store = new InMemoryClientAppliedCheckpointStore();
        }
    }
}
