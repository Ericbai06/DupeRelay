using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    internal sealed class SchedulerSnapshot
    {
        internal SimulationTickState TickState { get; }

        internal SchedulerSnapshot(SimulationTickState tickState)
        {
            TickState = tickState ?? throw new ArgumentNullException(nameof(tickState));
        }
    }

    internal sealed class RandomStateSnapshot
    {
        internal ulong SessionSeed { get; }
        internal IReadOnlyList<RandomStreamState> Streams { get; }

        internal RandomStateSnapshot(
            ulong sessionSeed,
            IReadOnlyList<RandomStreamState> streams)
        {
            if (sessionSeed == 0)
                throw new ArgumentOutOfRangeException(nameof(sessionSeed));
            SessionSeed = sessionSeed;
            Streams = streams ?? throw new ArgumentNullException(nameof(streams));
        }
    }

    internal static class SimulationSnapshotCodec
    {
        private const int SchemaVersion = 2;
        private const int MaximumEntries = 1_000_000;
        private const int MaximumFieldBytes = 16 * 1024 * 1024;

        internal static ImmutablePayload EncodeScheduler(SimulationTickState tick)
        {
            if (tick == null) throw new ArgumentNullException(nameof(tick));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(tick.CurrentTick);
            writer.Write(tick.ConfirmedTick);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static SchedulerSnapshot DecodeScheduler(ImmutablePayload payload)
        {
            using BinaryReader reader = Open(payload);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException(
                    "Scheduler snapshot schema is unsupported.");
            var tick = new SimulationTickState(
                reader.ReadInt64(),
                reader.ReadInt64());
            RequireEnd(reader, "scheduler");
            var snapshot = new SchedulerSnapshot(tick);
            if (!EncodeScheduler(tick).Equals(payload))
                throw new InvalidDataException(
                    "Scheduler snapshot is not canonically encoded.");
            return snapshot;
        }

        internal static ImmutablePayload EncodeRandom(
            ulong sessionSeed,
            IReadOnlyList<RandomStreamState> states)
        {
            if (sessionSeed == 0)
                throw new ArgumentOutOfRangeException(nameof(sessionSeed));
            if (states == null) throw new ArgumentNullException(nameof(states));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(sessionSeed);
            writer.Write(states.Count);
            foreach (RandomStreamState state in states)
            {
                WriteBytes(writer, state.StreamId.ToCanonicalBytes());
                writer.Write(state.Seed);
                writer.Write(state.State);
                writer.Write(state.DrawCount);
                writer.Write(state.AlgorithmVersion);
            }
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static RandomStateSnapshot DecodeRandom(
            ImmutablePayload payload)
        {
            using BinaryReader reader = Open(payload);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException(
                    "Random snapshot schema is unsupported.");
            ulong sessionSeed = reader.ReadUInt64();
            if (sessionSeed == 0)
                throw new InvalidDataException(
                    "Random snapshot session seed must be nonzero.");
            int count = ReadCount(reader, "random stream");
            var states = new List<RandomStreamState>(count);
            for (int index = 0; index < count; index++)
            {
                RandomStreamId streamId = DecodeRandomStreamId(ReadBytes(reader));
                states.Add(new RandomStreamState(
                    streamId,
                    reader.ReadUInt64(),
                    reader.ReadUInt64(),
                    reader.ReadInt64(),
                    reader.ReadInt32()));
            }
            RequireEnd(reader, "random");
            var snapshot = new RandomStateSnapshot(sessionSeed, states);
            if (!EncodeRandom(sessionSeed, states).Equals(payload))
                throw new InvalidDataException(
                    "Random snapshot is not canonically encoded.");
            return snapshot;
        }

        private static RandomStreamId DecodeRandomStreamId(byte[] bytes)
        {
            using var reader = new BinaryReader(
                new MemoryStream(bytes, writable: false), Encoding.UTF8, false);
            if (reader.ReadInt32() != RandomStreamId.CurrentSchemaVersion)
                throw new InvalidDataException("Random stream id schema is unsupported.");
            var kind = (RandomStreamKind)reader.ReadInt32();
            CanonicalEpochGeneration generation =
                new CanonicalEpochGeneration(reader.ReadInt64());
            int worldId = reader.ReadInt32();
            long sequenceOrTick = reader.ReadInt64();
            string domain = ReadString(reader);
            long revisionOrOrdinal = reader.ReadInt64();
            byte[] digest = ReadBytes(reader);
            RequireEnd(reader, "random stream id");
            RandomStreamId decoded = kind switch
            {
                RandomStreamKind.Command => RandomStreamId.Command(
                    generation, worldId, sequenceOrTick),
                RandomStreamKind.Tick => RandomStreamId.Tick(
                    generation, worldId, sequenceOrTick),
                RandomStreamKind.Control => RandomStreamId.Control(
                    generation, domain, revisionOrOrdinal),
                RandomStreamKind.Load => RandomStreamId.Load(
                    generation, new ImmutableDigest(digest)),
                _ => throw new InvalidDataException("Random stream kind is invalid.")
            };
            if (!decoded.ToCanonicalBytes().SequenceEqual(bytes))
                throw new InvalidDataException(
                    "Random stream id is not canonically encoded.");
            return decoded;
        }

        private static BinaryReader Open(ImmutablePayload payload)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidDataException("Simulation snapshot payload is required.");
            return new BinaryReader(
                new MemoryStream(payload.ToArray(), writable: false),
                Encoding.UTF8,
                false);
        }

        private static int ReadCount(BinaryReader reader, string field)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumEntries)
                throw new InvalidDataException(field + " count is invalid.");
            return count;
        }

        private static string ReadString(BinaryReader reader)
            => Encoding.UTF8.GetString(ReadBytes(reader));

        private static byte[] ReadBytes(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > MaximumFieldBytes
                || reader.BaseStream.Length - reader.BaseStream.Position < length)
                throw new InvalidDataException("Snapshot field length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Snapshot field is truncated.");
            return bytes;
        }

        private static void WriteBytes(BinaryWriter writer, byte[] bytes)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static void RequireEnd(BinaryReader reader, string section)
        {
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException(
                    section + " snapshot has trailing bytes.");
        }
    }
}
