using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client.Joining
{
    /// <summary>
    /// Holds the journal frames that arrived with the world snapshot until the
    /// client session runtime exists to replay them.
    /// </summary>
    /// <remarks>
    /// The snapshot freezes the world at its prefix anchor while the host's
    /// journal has already moved past it, and a joiner still at the Loading
    /// stage is excluded from live authority egress -- so these frames are the
    /// only way it can reach the head it was told to replay to. They cannot be
    /// delivered as ordinary authority sends: nothing on the client can route an
    /// authority frame until the runtime binds, which is on the far side of a
    /// world load lasting minutes. So they ride with the snapshot and wait here.
    /// </remarks>
    public sealed class ClientJournalBacklogSlot
    {
        private readonly object _gate = new object();
        private ImmutablePayload[] _frames;

        public void Publish(IReadOnlyList<ImmutablePayload> frames)
        {
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            var copy = new ImmutablePayload[frames.Count];
            for (int index = 0; index < frames.Count; index++)
            {
                copy[index] = frames[index]
                    ?? throw new ArgumentException(
                        "A journal backlog frame is absent.", nameof(frames));
            }
            lock (_gate) _frames = copy;
        }

        /// <summary>
        /// Takes the retained frames exactly once. A second tail replay in the
        /// same generation must not replay them again.
        /// </summary>
        public IReadOnlyList<ImmutablePayload> Take()
        {
            lock (_gate)
            {
                ImmutablePayload[] frames = _frames;
                _frames = null;
                return frames == null
                    ? Array.Empty<ImmutablePayload>()
                    : Array.AsReadOnly(frames);
            }
        }

        public void Clear()
        {
            lock (_gate) _frames = null;
        }
    }
}
