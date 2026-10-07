using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public abstract class ToolCommandCodec<TPayload> : ICommandPayloadCodec<TPayload>
        where TPayload : ICommandPayload
    {
        public int SchemaVersion => 1;
        public int MaximumPayloadBytes => 65536;

        public ImmutablePayload Encode(TPayload payload)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            Write(writer, payload);
            writer.Flush();
            if (stream.Length > MaximumPayloadBytes)
                throw new ArgumentException("Command payload is oversized.", nameof(payload));
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload encoded,
            out TPayload payload,
            out string error)
        {
            payload = default;
            error = string.Empty;
            if (encoded == null || encoded.Length > MaximumPayloadBytes)
            {
                error = "Command payload bytes are missing or oversized.";
                return false;
            }
            try
            {
                using var stream = new MemoryStream(encoded.ToArray(), false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                if (reader.ReadInt32() != SchemaVersion)
                    throw new InvalidDataException("Command payload schema is unsupported.");
                payload = Read(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Command payload has trailing bytes.");
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                payload = default;
                error = exception.Message;
                return false;
            }
        }

        protected abstract void Write(BinaryWriter writer, TPayload payload);
        protected abstract TPayload Read(BinaryReader reader);
    }

    public sealed class AreaToolCommitCodec : ToolCommandCodec<AreaToolCommit>
    {
        protected override void Write(BinaryWriter writer, AreaToolCommit value)
        {
            writer.Write(value.WorldId); writer.Write(value.CellStart); writer.Write(value.CellEnd);
            ToolProposalWire.WritePosition(writer, value.Min);
            ToolProposalWire.WritePosition(writer, value.Max);
            ToolProposalWire.WritePriority(writer, value.Priority);
        }

        protected override AreaToolCommit Read(BinaryReader reader)
            => new AreaToolCommit(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                ToolProposalWire.ReadPosition(reader), ToolProposalWire.ReadPosition(reader),
                ToolProposalWire.ReadPriority(reader));
    }

    public sealed class CellDragCommitCodec : ToolCommandCodec<CellDragCommit>
    {
        protected override void Write(BinaryWriter writer, CellDragCommit value)
        {
            writer.Write((int)value.Kind); writer.Write(value.WorldId); writer.Write(value.Cell);
            writer.Write(value.DistanceFromOrigin);
            ToolProposalWire.WritePriority(writer, value.Priority);
            ToolProposalWire.WriteStrings(writer, value.EnabledFilters);
        }

        protected override CellDragCommit Read(BinaryReader reader)
            => new CellDragCommit((CellDragToolKind)reader.ReadInt32(), reader.ReadInt32(),
                reader.ReadInt32(), reader.ReadInt32(), ToolProposalWire.ReadPriority(reader),
                ToolProposalWire.ReadStrings(reader));
    }

    public sealed class DisconnectCommitCodec : ToolCommandCodec<DisconnectCommit>
    {
        protected override void Write(BinaryWriter writer, DisconnectCommit value)
        {
            writer.Write(value.WorldId); writer.Write(value.CellStart); writer.Write(value.CellEnd);
            ToolProposalWire.WritePosition(writer, value.DownPosition);
            ToolProposalWire.WritePosition(writer, value.UpPosition);
        }

        protected override DisconnectCommit Read(BinaryReader reader)
            => new DisconnectCommit(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                ToolProposalWire.ReadPosition(reader), ToolProposalWire.ReadPosition(reader));
    }

    public sealed class DigCommitCodec : ToolCommandCodec<DigCommit>
    {
        protected override void Write(BinaryWriter writer, DigCommit value)
        {
            writer.Write(value.WorldId); writer.Write(value.Cell); writer.Write(value.AnimationDelay);
            ToolProposalWire.WritePriority(writer, value.Priority);
        }

        protected override DigCommit Read(BinaryReader reader)
            => new DigCommit(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                ToolProposalWire.ReadPriority(reader));
    }

    public sealed class BuildingLifecycleCommitCodec
        : ToolCommandCodec<BuildingLifecycleCommit>
    {
        protected override void Write(BinaryWriter writer, BuildingLifecycleCommit value)
            => writer.Write((int)value.Action);
        protected override BuildingLifecycleCommit Read(BinaryReader reader)
            => new BuildingLifecycleCommit((BuildingLifecycleAction)reader.ReadInt32());
    }

    public sealed class CopySettingsCommitCodec : ToolCommandCodec<CopySettingsCommit>
    {
        protected override void Write(BinaryWriter writer, CopySettingsCommit value)
            => ToolProposalWire.WriteTarget(writer, value.SourceTargetId);
        protected override CopySettingsCommit Read(BinaryReader reader)
            => new CopySettingsCommit(ToolProposalWire.ReadTarget(reader));
    }

    public sealed class MoveCommitCodec : ToolCommandCodec<MoveCommit>
    {
        protected override void Write(BinaryWriter writer, MoveCommit value)
        { writer.Write(value.DestinationWorldId); writer.Write(value.Cell); }
        protected override MoveCommit Read(BinaryReader reader)
            => new MoveCommit(reader.ReadInt32(), reader.ReadInt32());
    }

    public sealed class EntityPriorityCommitCodec : ToolCommandCodec<EntityPriorityCommit>
    {
        protected override void Write(BinaryWriter writer, EntityPriorityCommit value)
            => ToolProposalWire.WritePriority(writer, value.Priority);
        protected override EntityPriorityCommit Read(BinaryReader reader)
            => new EntityPriorityCommit(ToolProposalWire.ReadPriority(reader));
    }

    public sealed class BuildCommitCodec : ToolCommandCodec<BuildCommit>
    {
        protected override void Write(BinaryWriter writer, BuildCommit value)
        {
            writer.Write((int)value.Kind); writer.Write(value.Cell);
            ToolProposalWire.WritePosition(writer, value.Position);
            writer.Write(value.Orientation.Value);
            ToolProposalWire.WriteString(writer, value.BuildingDefId);
            writer.Write(value.PrefabHash);
            ToolProposalWire.WriteStrings(writer, value.SelectedElementIds);
            writer.Write(value.Temperature);
            ToolProposalWire.WriteString(writer, value.FacadeId);
            writer.Write(value.PriorityClass); writer.Write(value.PriorityValue);
            writer.Write(value.ObjectLayer); writer.Write(value.ReplacementAllowed);
            writer.Write(value.TimeBuilt);
            WriteIdentity(writer, value.Identity);
            writer.Write(value.UtilityConnections);
            writer.Write(value.ExistingUtility);
        }

        protected override BuildCommit Read(BinaryReader reader)
        {
            var kind = (BuildMaterializationKind)reader.ReadInt32();
            int cell = reader.ReadInt32();
            WorldPosition position = ToolProposalWire.ReadPosition(reader);
            var orientation = new BuildOrientation(reader.ReadInt32());
            string definition = ToolProposalWire.ReadString(reader);
            int prefabHash = reader.ReadInt32();
            var elements = ToolProposalWire.ReadStrings(reader);
            float temperature = reader.ReadSingle();
            string facade = ToolProposalWire.ReadString(reader);
            int priorityClass = reader.ReadInt32();
            int priorityValue = reader.ReadInt32();
            int objectLayer = reader.ReadInt32();
            bool replacement = reader.ReadBoolean();
            float timeBuilt = reader.ReadSingle();
            EntityLifecycleIdentity identity = ReadIdentity(reader);
            int utilityConnections = -1;
            bool existingUtility = false;
            if (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                utilityConnections = reader.ReadInt32();
                existingUtility = reader.ReadBoolean();
            }
            return new BuildCommit(kind, cell, position, orientation, definition, prefabHash,
                elements, temperature, facade, priorityClass, priorityValue, objectLayer,
                replacement, timeBuilt, identity, utilityConnections, existingUtility);
        }

        private static void WriteIdentity(BinaryWriter writer, EntityLifecycleIdentity value)
        {
            writer.Write(value.NetId); writer.Write(value.Revision);
            writer.Write((int)value.Descriptor.Family);
            writer.Write(value.Descriptor.PrefabHash); writer.Write(value.Descriptor.WorldId);
        }

        private static EntityLifecycleIdentity ReadIdentity(BinaryReader reader)
        {
            long netId = reader.ReadInt64(); long revision = reader.ReadInt64();
            var family = (EntityFamily)reader.ReadInt32();
            int prefabHash = reader.ReadInt32(); int worldId = reader.ReadInt32();
            return new EntityLifecycleIdentity(netId, revision,
                new EntityAllocationDescriptor(family, prefabHash, worldId));
        }
    }
}
