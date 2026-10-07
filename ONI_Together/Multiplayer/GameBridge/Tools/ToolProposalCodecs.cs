using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public static class ToolProposalProtocol
    {
        public const int SchemaVersion = 1;
        public const int MaximumBytes = 65536;
    }

    public sealed class BuildProposalCodec : ProposalWireCodec<BuildProposal>
    {
        protected override void Write(BinaryWriter writer, BuildProposal value)
        {
            writer.Write(value.WorldId);
            writer.Write(value.Orientation.Value);
            ToolProposalWire.WriteString(writer, value.BuildingDefId);
            ToolProposalWire.WriteInts(writer, value.Cells);
            ToolProposalWire.WriteStrings(writer, value.SelectedElementIds);
            ToolProposalWire.WriteString(writer, value.FacadeId);
            writer.Write(value.PriorityClass);
            writer.Write(value.PriorityValue);
            writer.Write(value.IsUtilityPath);
        }

        protected override BuildProposal Read(BinaryReader reader)
        {
            int worldId = reader.ReadInt32();
            var orientation = new BuildOrientation(reader.ReadInt32());
            string definitionId = ToolProposalWire.ReadString(reader);
            IReadOnlyList<int> cells = ToolProposalWire.ReadInts(reader);
            IReadOnlyList<string> elements = ToolProposalWire.ReadStrings(reader);
            string facadeId = ToolProposalWire.ReadString(reader);
            int priorityClass = reader.ReadInt32();
            int priorityValue = reader.ReadInt32();
            bool isUtilityPath = reader.BaseStream.Position < reader.BaseStream.Length
                && reader.ReadBoolean();
            return new BuildProposal(
                worldId,
                cells,
                orientation,
                definitionId,
                elements,
                facadeId,
                priorityClass,
                priorityValue,
                isUtilityPath);
        }
    }

    public interface IProposalWireCodec<TProposal> : IProposalDecoder<TProposal>
        where TProposal : ICommandProposal
    {
        ImmutablePayload Encode(TProposal proposal);
    }

    public sealed class CellRangeToolProposalCodec
        : ProposalWireCodec<CellRangeToolProposal>
    {
        protected override void Write(BinaryWriter writer, CellRangeToolProposal value)
        {
            writer.Write((int)value.Action);
            writer.Write(value.WorldId);
            writer.Write(value.CellStart);
            writer.Write(value.CellEnd);
            ToolProposalWire.WritePosition(writer, value.Min);
            ToolProposalWire.WritePosition(writer, value.Max);
            writer.Write(value.DistanceFromOrigin);
            writer.Write(value.AnimationDelay);
            ToolProposalWire.WritePriority(writer, value.Priority);
            ToolProposalWire.WriteStrings(writer, value.EnabledFilters);
        }

        protected override CellRangeToolProposal Read(BinaryReader reader)
            => new CellRangeToolProposal(
                (CellRangeToolAction)reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                ToolProposalWire.ReadPosition(reader),
                ToolProposalWire.ReadPosition(reader),
                reader.ReadInt32(),
                reader.ReadInt32(),
                ToolProposalWire.ReadPriority(reader),
                ToolProposalWire.ReadStrings(reader));
    }

    public sealed class BuildingLifecycleProposalCodec
        : ProposalWireCodec<BuildingLifecycleProposal>
    {
        protected override void Write(BinaryWriter writer, BuildingLifecycleProposal value)
        {
            ToolProposalWire.WriteTarget(writer, value.Target);
            writer.Write((int)value.Action);
        }

        protected override BuildingLifecycleProposal Read(BinaryReader reader)
            => new BuildingLifecycleProposal(
                ToolProposalWire.ReadTarget(reader),
                (BuildingLifecycleAction)reader.ReadInt32());
    }

    public sealed class CopySettingsProposalCodec
        : ProposalWireCodec<CopySettingsProposal>
    {
        protected override void Write(BinaryWriter writer, CopySettingsProposal value)
        {
            ToolProposalWire.WriteTarget(writer, value.Source);
            ToolProposalWire.WriteTarget(writer, value.Destination);
        }

        protected override CopySettingsProposal Read(BinaryReader reader)
            => new CopySettingsProposal(
                ToolProposalWire.ReadTarget(reader),
                ToolProposalWire.ReadTarget(reader));
    }

    public sealed class MoveProposalCodec : ProposalWireCodec<MoveProposal>
    {
        protected override void Write(BinaryWriter writer, MoveProposal value)
        {
            ToolProposalWire.WriteTarget(writer, value.Target);
            writer.Write(value.DestinationWorldId);
            writer.Write(value.Cell);
        }

        protected override MoveProposal Read(BinaryReader reader)
            => new MoveProposal(
                ToolProposalWire.ReadTarget(reader),
                reader.ReadInt32(),
                reader.ReadInt32());
    }

    public sealed class EntityPriorityProposalCodec
        : ProposalWireCodec<EntityPriorityProposal>
    {
        protected override void Write(BinaryWriter writer, EntityPriorityProposal value)
        {
            ToolProposalWire.WriteTarget(writer, value.Target);
            ToolProposalWire.WritePriority(writer, value.Priority);
        }

        protected override EntityPriorityProposal Read(BinaryReader reader)
            => new EntityPriorityProposal(
                ToolProposalWire.ReadTarget(reader),
                ToolProposalWire.ReadPriority(reader));
    }

    public abstract class ProposalWireCodec<TProposal> : IProposalWireCodec<TProposal>
        where TProposal : ICommandProposal
    {
        public ImmutablePayload Encode(TProposal proposal)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(ToolProposalProtocol.SchemaVersion);
            Write(writer, proposal);
            writer.Flush();
            if (stream.Length > ToolProposalProtocol.MaximumBytes)
                throw new ArgumentException("Proposal exceeds canonical size limit.", nameof(proposal));
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload proposal,
            out TProposal decoded,
            out string error)
        {
            decoded = default;
            error = string.Empty;
            if (proposal == null
                || proposal.Length > ToolProposalProtocol.MaximumBytes)
            {
                error = "Proposal bytes are missing or oversized.";
                return false;
            }
            try
            {
                using var stream = new MemoryStream(proposal.ToArray(), false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                if (reader.ReadInt32() != ToolProposalProtocol.SchemaVersion)
                    throw new InvalidDataException("Proposal schema is unsupported.");
                decoded = Read(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Proposal has trailing bytes.");
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException
                || exception is EndOfStreamException)
            {
                decoded = default;
                error = exception.Message;
                return false;
            }
        }

        protected abstract void Write(BinaryWriter writer, TProposal value);
        protected abstract TProposal Read(BinaryReader reader);
    }

    internal static class ToolProposalWire
    {
        private const int MaximumItems = 128;
        private const int MaximumStringBytes = 1024;

        public static void WritePriority(BinaryWriter writer, ToolPriority value)
        {
            writer.Write(value.PriorityClass);
            writer.Write(value.PriorityValue);
        }

        public static ToolPriority ReadPriority(BinaryReader reader)
            => new ToolPriority(reader.ReadInt32(), reader.ReadInt32());

        public static void WritePosition(BinaryWriter writer, WorldPosition value)
        {
            writer.Write(value.X);
            writer.Write(value.Y);
            writer.Write(value.Z);
        }

        public static WorldPosition ReadPosition(BinaryReader reader)
            => new WorldPosition(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        public static void WriteTarget(BinaryWriter writer, SyncTargetId value)
        {
            writer.Write((int)value.Scope);
            writer.Write(value.WorldId);
            writer.Write(value.NetId);
            writer.Write(value.LifecycleRevision);
            writer.Write(value.PrefabHash);
            writer.Write(value.CellStart);
            writer.Write(value.CellEnd);
        }

        public static SyncTargetId ReadTarget(BinaryReader reader)
            => new SyncTargetId(
                (CommandScope)reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt64(),
                reader.ReadInt64(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32());

        public static void WriteStrings(BinaryWriter writer, IReadOnlyList<string> values)
        {
            if (values.Count > MaximumItems)
                throw new ArgumentException("Too many canonical string values.");
            writer.Write(values.Count);
            foreach (string value in values)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                if (bytes.Length > MaximumStringBytes)
                    throw new ArgumentException("Canonical string is too long.");
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }

        public static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            if (bytes.Length > MaximumStringBytes)
                throw new ArgumentException("Canonical string is too long.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        public static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > MaximumStringBytes)
                throw new InvalidDataException("Canonical string length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }

        public static void WriteInts(BinaryWriter writer, IReadOnlyList<int> values)
        {
            if (values.Count > MaximumItems)
                throw new ArgumentException("Too many canonical integer values.");
            writer.Write(values.Count);
            foreach (int value in values)
                writer.Write(value);
        }

        public static IReadOnlyList<int> ReadInts(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumItems)
                throw new InvalidDataException("Canonical integer count is invalid.");
            var values = new int[count];
            for (int index = 0; index < count; index++)
                values[index] = reader.ReadInt32();
            return values;
        }

        public static IReadOnlyList<string> ReadStrings(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumItems)
                throw new InvalidDataException("Canonical string count is invalid.");
            var values = new string[count];
            for (int index = 0; index < count; index++)
            {
                int length = reader.ReadInt32();
                if (length < 0 || length > MaximumStringBytes)
                    throw new InvalidDataException("Canonical string length is invalid.");
                byte[] bytes = reader.ReadBytes(length);
                if (bytes.Length != length)
                    throw new EndOfStreamException();
                values[index] = Encoding.UTF8.GetString(bytes);
            }
            return values;
        }
    }
}
