using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed partial class IncubationPendingLifecyclePort
    {
        private static ImmutablePayload Encode(
            IEnumerable<PendingIncubationRecord> entries)
        {
            PendingIncubationRecord[] ordered = entries.OrderBy(
                entry => entry.IncubatorTarget,
                SyncTargetComparer.Instance).ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(ordered.Length);
            foreach (PendingIncubationRecord entry in ordered)
                WriteEntry(writer, entry);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private static void WriteEntry(
            BinaryWriter writer,
            PendingIncubationRecord entry)
        {
            WriteTarget(writer, entry.IncubatorTarget);
            WriteString(writer, entry.CreatureTemplateId);
            writer.Write(entry.CreaturePrefabHash);
            writer.Write(0);
            writer.Write(entry.Identity.NetId);
            writer.Write(entry.Identity.Revision);
            writer.Write(entry.Identity.Descriptor.WorldId);
            writer.Write(entry.Identity.Descriptor.PrefabHash);
        }

        private static IReadOnlyList<PendingIncubationRecord> Decode(
            ImmutablePayload payload)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidDataException("Pending incubation payload is required.");
            try
            {
                IReadOnlyList<PendingIncubationRecord> entries = DecodeCore(payload);
                if (!Encode(entries).Equals(payload))
                    throw new InvalidDataException(
                        "Pending incubation payload is not canonical.");
                return entries;
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException(
                    "Pending incubation payload is truncated.", exception);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException(
                    "Pending creature template id is not UTF-8.", exception);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    "Pending incubation payload has invalid fields.", exception);
            }
        }

        private static IReadOnlyList<PendingIncubationRecord> DecodeCore(
            ImmutablePayload payload)
        {
            using var stream = new MemoryStream(payload.ToArray(), writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, false);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException(
                    "Pending incubation schema version is unsupported.");
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumEntries)
                throw new InvalidDataException("Pending incubation entry count is invalid.");
            var entries = new List<PendingIncubationRecord>(count);
            var targets = new HashSet<SyncTargetId>();
            for (int index = 0; index < count; index++)
            {
                PendingIncubationRecord entry = ReadEntry(reader);
                if (!targets.Add(entry.IncubatorTarget))
                    throw new InvalidDataException("Pending incubation target is duplicated.");
                entries.Add(entry);
            }
            if (stream.Position != stream.Length)
                throw new InvalidDataException("Pending incubation payload has trailing bytes.");
            return entries;
        }

        private static PendingIncubationRecord ReadEntry(BinaryReader reader)
        {
            SyncTargetId incubator = ReadTarget(reader);
            string templateId = ReadString(reader);
            int prefabHash = reader.ReadInt32();
            if (reader.ReadInt32() != 0)
            {
                throw new InvalidDataException(
                    "Native incubation template arguments must be empty.");
            }
            long netId = reader.ReadInt64();
            long revision = reader.ReadInt64();
            int worldId = reader.ReadInt32();
            int identityPrefabHash = reader.ReadInt32();
            var descriptor = new EntityAllocationDescriptor(
                EntityFamily.Creature, identityPrefabHash, worldId);
            var identity = new EntityLifecycleIdentity(netId, revision, descriptor);
            return new PendingIncubationRecord(
                new PendingIncubationTransition(incubator, templateId, prefabHash),
                identity);
        }

        private static void WriteTarget(BinaryWriter writer, SyncTargetId target)
        {
            writer.Write((int)target.Scope);
            writer.Write(target.WorldId);
            writer.Write(target.NetId);
            writer.Write(target.LifecycleRevision);
            writer.Write(target.PrefabHash);
        }

        private static SyncTargetId ReadTarget(BinaryReader reader)
        {
            var scope = (CommandScope)reader.ReadInt32();
            int worldId = reader.ReadInt32();
            long netId = reader.ReadInt64();
            long revision = reader.ReadInt64();
            int prefabHash = reader.ReadInt32();
            return scope == CommandScope.Building
                ? SyncTargetId.Building(worldId, netId, revision, prefabHash)
                : scope == CommandScope.Entity
                    ? SyncTargetId.Entity(worldId, netId, revision, prefabHash)
                    : throw new InvalidDataException(
                        "Pending incubator target is not lifecycle-bound.");
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = CanonicalUtf8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > MaximumTemplateIdBytes)
                throw new InvalidDataException(
                    "Pending creature template id length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return CanonicalUtf8.GetString(bytes);
        }

        private static void ValidateTemplateId(string templateId)
        {
            int length;
            try
            {
                length = CanonicalUtf8.GetByteCount(templateId);
            }
            catch (EncoderFallbackException exception)
            {
                throw new ArgumentException(
                    "Creature template id is not valid UTF-8.",
                    nameof(templateId),
                    exception);
            }
            if (length <= 0 || length > MaximumTemplateIdBytes)
                throw new ArgumentOutOfRangeException(nameof(templateId));
        }

        private enum LedgerOperation { Start = 1, Complete = 2 }

        private sealed class LedgerReservationResult :
            IAuthorityPlanReservationResult
        {
            public IAuthorityPlanReservationHandle Reservation { get; }
            internal PendingIncubationRecord Pending { get; }

            internal LedgerReservationResult(
                IAuthorityPlanReservationHandle reservation,
                PendingIncubationRecord pending)
            {
                Reservation = reservation
                    ?? throw new ArgumentNullException(nameof(reservation));
                Pending = pending ?? throw new ArgumentNullException(nameof(pending));
            }
        }

        private sealed class LedgerReservation :
            IAuthorityPlanReservationControl
        {
            private readonly IncubationPendingLifecyclePort _owner;
            private bool _terminal;
            internal PendingIncubationRecord Pending { get; }
            internal LedgerOperation Operation { get; }

            internal LedgerReservation(
                IncubationPendingLifecyclePort owner,
                PendingIncubationRecord pending,
                LedgerOperation operation)
            {
                _owner = owner;
                Pending = pending;
                Operation = operation;
            }

            public void AbortBeforePublication()
            {
                RequireActive();
                _owner.Abort(this);
                _terminal = true;
            }

            public void CommitAfterJournalAppend()
            {
                RequireActive();
                _owner.Commit(this);
                _terminal = true;
            }

            public void PoisonAfterPublicationFailure()
            {
                _owner.Poison(this);
                _terminal = true;
            }

            private void RequireActive()
            {
                if (_terminal)
                    throw new InvalidOperationException(
                        "Incubation reservation is terminal.");
            }
        }

        private sealed class SyncTargetComparer : IComparer<SyncTargetId>
        {
            internal static readonly SyncTargetComparer Instance = new();

            public int Compare(SyncTargetId left, SyncTargetId right)
            {
                int result = ((int)left.Scope).CompareTo((int)right.Scope);
                if (result != 0) return result;
                result = left.WorldId.CompareTo(right.WorldId);
                if (result != 0) return result;
                result = left.NetId.CompareTo(right.NetId);
                if (result != 0) return result;
                result = left.LifecycleRevision.CompareTo(right.LifecycleRevision);
                return result != 0
                    ? result
                    : left.PrefabHash.CompareTo(right.PrefabHash);
            }
        }
    }
}
