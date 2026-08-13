using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class RandomStreamState
    {
        public const int XorShift64StarVersion = 1;
        public RandomStreamId StreamId { get; }
        public ulong Seed { get; }
        public ulong State { get; }
        public long DrawCount { get; }
        public int AlgorithmVersion { get; }

        public RandomStreamState(
            RandomStreamId streamId,
            ulong seed,
            ulong state,
            long drawCount,
            int algorithmVersion)
        {
            StreamId = streamId ?? throw new ArgumentNullException(nameof(streamId));
            if (seed == 0 || state == 0)
                throw new ArgumentOutOfRangeException(nameof(seed));
            if (drawCount < 0)
                throw new ArgumentOutOfRangeException(nameof(drawCount));
            if (algorithmVersion != XorShift64StarVersion)
                throw new ArgumentOutOfRangeException(nameof(algorithmVersion));
            Seed = seed;
            State = state;
            DrawCount = drawCount;
            AlgorithmVersion = algorithmVersion;
        }
    }

    public interface IDeterministicRandomStream : ICommandRandomScope
    {
        RandomStreamState Capture();
    }

    public interface ISessionRandomStatePort : IReadOnlyStateHashContributor
    {
        bool IsBound { get; }
        IDeterministicRandomStream Create(RandomStreamId streamId);
        IDeterministicRandomStream Get(RandomStreamId streamId);

        /// <summary>
        /// Drops per-tick streams for ticks strictly before <paramref name="tick"/>.
        /// </summary>
        /// <remarks>
        /// A zero-command tick mints one stream per active world and nothing
        /// ever reads it back -- Get has no callers anywhere in the mod, so a
        /// tick stream is never drawn from. Its DrawCount stays 0 and its State
        /// stays the seed, which DeriveSeed derives from the id alone. So the
        /// whole retained set contributes exactly what the tick number already
        /// says, while making the every-tick Capture O(elapsed ticks): measured
        /// at 1.26ms climbing to 14.32ms within 90 seconds.
        ///
        /// Host and client both call this from the same place -- the
        /// commands.Count == 0 branch, with the same lease tick -- so the two
        /// sides retire in lockstep and their state hashes stay comparable.
        /// </remarks>
        int RetireTickStreamsBefore(long tick);
        ImmutablePayload CaptureCanonicalSnapshotState();
        void RestoreCanonicalSnapshotState(ImmutablePayload state);
        void ResetSessionBinding();
    }

    public sealed class SessionRandomStateSlot : ISessionRandomStatePort
    {
        private RandomStateBridge _bound;

        public bool IsBound => _bound != null;
        public string ContributorId => RandomStateBridge.StateHashContributorId;

        public IDeterministicRandomStream Create(RandomStreamId streamId)
            => RequireBound().Create(streamId);

        public IDeterministicRandomStream Get(RandomStreamId streamId)
            => RequireBound().Get(streamId);

        public int RetireTickStreamsBefore(long tick)
            => RequireBound().RetireTickStreamsBefore(tick);

        public ImmutablePayload CaptureCanonicalSnapshotState()
        {
            RandomStateBridge state = RequireBound();
            return SimulationSnapshotCodec.EncodeRandom(
                state.SessionSeed, state.Capture());
        }

        public ImmutablePayload CaptureCanonicalState()
            => CaptureCanonicalSnapshotState();

        public void RestoreCanonicalSnapshotState(ImmutablePayload state)
        {
            RandomStateSnapshot snapshot =
                SimulationSnapshotCodec.DecodeRandom(state);
            var restored = new RandomStateBridge(snapshot.SessionSeed);
            restored.Restore(snapshot.Streams);
            _bound = restored;
        }

        public void ResetSessionBinding()
            => _bound = null;

        private RandomStateBridge RequireBound()
            => _bound ?? throw new InvalidOperationException(
                "Session random state is not bound to a canonical snapshot.");
    }

    internal sealed class RandomStateBridge
    {
        public const string StateHashContributorId = "simulation.random-streams/v1";

        private readonly ulong _sessionSeed;
        private readonly Dictionary<RandomStreamId, Stream> _streams = new();

        internal ulong SessionSeed => _sessionSeed;

        internal RandomStateBridge(ulong sessionSeed)
        {
            if (sessionSeed == 0)
                throw new ArgumentOutOfRangeException(nameof(sessionSeed));
            _sessionSeed = sessionSeed;
        }

        public IDeterministicRandomStream Create(RandomStreamId streamId)
        {
            if (streamId == null)
                throw new ArgumentNullException(nameof(streamId));
            ulong seed = DeriveSeed(streamId);
            var stream = new Stream(new RandomStreamState(
                streamId, seed, seed, 0, RandomStreamState.XorShift64StarVersion));
            if (!_streams.TryAdd(streamId, stream))
                throw new InvalidOperationException($"Random stream '{streamId}' already exists.");
            return stream;
        }

        public IDeterministicRandomStream Get(RandomStreamId streamId)
        {
            if (!_streams.TryGetValue(streamId, out Stream stream))
                throw new KeyNotFoundException($"Random stream '{streamId}' is not registered.");
            return stream;
        }

        internal int RetireTickStreamsBefore(long tick)
        {
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            // Scanning the whole dictionary is fine precisely because this runs
            // every zero-command tick: the retained set stays at roughly one
            // entry per active world, so there is nothing to accumulate.
            List<RandomStreamId> retired = null;
            foreach (RandomStreamId id in _streams.Keys)
            {
                if (id.Kind != RandomStreamKind.Tick || id.SequenceOrTick >= tick)
                    continue;
                (retired ??= new List<RandomStreamId>()).Add(id);
            }
            if (retired == null) return 0;
            foreach (RandomStreamId id in retired)
                _streams.Remove(id);
            return retired.Count;
        }

        public IReadOnlyList<RandomStreamState> Capture()
            => _streams.Values.Select(stream => stream.Capture())
                .OrderBy(state => state.StreamId.ToString(), StringComparer.Ordinal)
                .ToArray();

        public void Restore(IEnumerable<RandomStreamState> states)
        {
            if (states == null)
                throw new ArgumentNullException(nameof(states));
            var restored = new Dictionary<RandomStreamId, Stream>();
            foreach (RandomStreamState state in states)
            {
                if (state == null || state.Seed != DeriveSeed(state.StreamId)
                    || !restored.TryAdd(state.StreamId, new Stream(state)))
                    throw new ArgumentException(
                        "Random stream snapshot contains invalid entries.", nameof(states));
            }
            _streams.Clear();
            foreach (KeyValuePair<RandomStreamId, Stream> item in restored)
                _streams.Add(item.Key, item.Value);
        }

        private ulong DeriveSeed(RandomStreamId streamId)
        {
            byte[] key = BitConverter.GetBytes(_sessionSeed);
            using var hmac = new HMACSHA256(key);
            byte[] digest = hmac.ComputeHash(streamId.ToCanonicalBytes());
            ulong seed = BitConverter.ToUInt64(digest, 0);
            return seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        private sealed class Stream : IDeterministicRandomStream
        {
            private readonly ulong _seed;
            private ulong _state;
            private long _drawCount;

            public RandomStreamId StreamId { get; }

            public Stream(RandomStreamState state)
            {
                StreamId = state.StreamId;
                _seed = state.Seed;
                _state = state.State;
                _drawCount = state.DrawCount;
            }

            public ulong NextUInt64()
            {
                if (_drawCount == long.MaxValue)
                    throw new OverflowException("Random stream draw count is exhausted.");
                ulong value = _state;
                value ^= value >> 12;
                value ^= value << 25;
                value ^= value >> 27;
                _state = value;
                _drawCount++;
                return value * 2685821657736338717UL;
            }

            public RandomStreamState Capture()
                => new(
                    StreamId,
                    _seed,
                    _state,
                    _drawCount,
                    RandomStreamState.XorShift64StarVersion);
        }
    }
}
