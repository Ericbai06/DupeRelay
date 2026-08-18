using System;
using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// The production applied-checkpoint store: one checkpoint held in process
    /// memory, for the life of the process.
    /// </summary>
    /// <remarks>
    /// It never touches the disk, and that is the point. The only reader of a
    /// checkpoint is the live-native rebind, and Restore compares the
    /// checkpoint's receipt field by field against the live apply cursor -- so
    /// it can only ever accept one produced by this process with this native
    /// world still loaded. A client that comes back after the process died
    /// rejoins Fresh, which takes the admission snapshot and does not read the
    /// store at all. Persisting the checkpoint therefore bought nothing, and it
    /// cost a write-through, flushed, atomically replaced file on the Unity main
    /// thread once per applied tick.
    ///
    /// Resuming a session across a process restart is not this type's job. That
    /// is the recovery artifact of RWMT 18.7 -- native save plus deterministic
    /// digests plus pending tail -- and it does not get built by putting the
    /// fsync back here.
    /// </remarks>
    public sealed class InMemoryClientAppliedCheckpointStore
        : IClientAppliedCheckpointStore
    {
        private readonly object _gate = new object();

        /// <summary>
        /// The committed checkpoint, or null when the store holds none.
        /// </summary>
        /// <remarks>
        /// Held by reference: <see cref="ClientAppliedCheckpoint"/> and every
        /// member it exposes are immutable -- the envelope bytes are copied into
        /// ImmutablePayload at construction -- so this is the same object the
        /// coordinator keeps, not a second retained copy of the pending journal
        /// tail.
        /// </remarks>
        private ClientAppliedCheckpoint _current;

        public ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                if (_current == null)
                    return ClientCheckpointReadResult.Missing();
                if (!_current.Identity.ExactlyEquals(identity))
                {
                    // Foreign is terminal, never Missing: reporting "no
                    // checkpoint" here would let a reconnect quietly restart
                    // from something that is not the session it was admitted
                    // to.
                    throw new InvalidOperationException(
                        "Client checkpoint identity does not match.");
                }
                return ClientCheckpointReadResult.FoundCheckpoint(_current);
            }
        }

        public ClientCheckpointCommitResult Commit(
            long expectedRevision,
            ClientAppliedCheckpoint checkpoint)
        {
            if (expectedRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedRevision));
            if (checkpoint == null)
                throw new ArgumentNullException(nameof(checkpoint));
            if (expectedRevision == long.MaxValue)
            {
                return ClientCheckpointCommitResult.Rejected(
                    "Client checkpoint revision cannot advance beyond Int64.MaxValue.");
            }

            lock (_gate)
            {
                ClientAppliedCheckpoint current = _current;
                if (current != null)
                {
                    if (!current.Identity.ExactlyEquals(checkpoint.Identity))
                    {
                        return ClientCheckpointCommitResult.Rejected(
                            "Client checkpoint identity CAS failed.");
                    }
                    if (current.ExactlyEquals(checkpoint))
                        return ClientCheckpointCommitResult.AlreadyCommitted(current);
                    if (current.Revision != expectedRevision)
                    {
                        return ClientCheckpointCommitResult.Rejected(
                            "Client checkpoint revision CAS failed.");
                    }
                }
                else if (expectedRevision != 0)
                {
                    return ClientCheckpointCommitResult.Rejected(
                        "Client checkpoint is missing for the requested revision.");
                }

                if (checkpoint.Revision != expectedRevision + 1)
                {
                    return ClientCheckpointCommitResult.Rejected(
                        "Client checkpoint revision must advance exactly once.");
                }

                _current = checkpoint;
                return ClientCheckpointCommitResult.Committed(checkpoint);
            }
        }

        public void Clear(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                if (_current != null
                    && !_current.Identity.ExactlyEquals(identity))
                {
                    throw new InvalidOperationException(
                        "Client checkpoint clear identity does not match current.");
                }
                _current = null;
            }
        }

        public void DiscardForeign(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                if (_current == null
                    || _current.Identity.ExactlyEquals(identity))
                {
                    return;
                }
                _current = null;
            }
        }
    }
}
