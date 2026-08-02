using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class CommandCodec
    {
        private const uint Magic = 0x4f4e4943;
        private const int MaximumStringBytes = 4096;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public int SchemaVersion { get; }
        public int MaximumCommandBytes { get; }

        public CommandCodec(int schemaVersion, int maximumCommandBytes)
        {
            if (schemaVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumCommandBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumCommandBytes));
            SchemaVersion = schemaVersion;
            MaximumCommandBytes = maximumCommandBytes;
        }

        public ImmutablePayload Encode(ONIScheduledCommand command, SyncRegistry registry)
        {
            CommandRejection rejection = Validate(command, registry);
            if (rejection != null)
                throw new ArgumentException(rejection.ToString(), nameof(command));

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Utf8, true))
            {
                WriteCommand(writer, command);
                writer.Flush();
                if (stream.Length > MaximumCommandBytes)
                    throw new ArgumentException("Canonical command exceeds the configured size limit.", nameof(command));
                return new ImmutablePayload(stream.ToArray());
            }
        }

        public bool TryDecode(
            ImmutablePayload bytes,
            SyncRegistry registry,
            out ONIScheduledCommand command,
            out CommandRejection rejection)
        {
            command = null;
            rejection = ValidateWireInput(bytes, registry);
            if (rejection != null)
                return false;

            try
            {
                command = DecodeChecked(bytes.ToArray());
                rejection = Validate(command, registry);
                if (rejection == null)
                    return true;
                command = null;
                return false;
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ArgumentException
                || exception is DecoderFallbackException
                || exception is EndOfStreamException)
            {
                command = null;
                rejection = new CommandRejection(
                    CommandRejectionCode.InvalidWireFormat,
                    exception.Message);
                return false;
            }
        }

        private ONIScheduledCommand DecodeChecked(byte[] bytes)
        {
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (BinaryReader reader = new BinaryReader(stream, Utf8, true))
            {
                if (reader.ReadUInt32() != Magic)
                    throw new InvalidDataException("Command magic does not match.");
                int schemaVersion = reader.ReadInt32();
                if (schemaVersion != SchemaVersion)
                    throw new InvalidDataException("Command schema version is not supported.");

                ONIScheduledCommand command = ReadCommand(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Canonical command has trailing bytes.");
                return command;
            }
        }

        private void WriteCommand(BinaryWriter writer, ONIScheduledCommand command)
        {
            writer.Write(Magic);
            writer.Write(SchemaVersion);
            writer.Write(command.ProtocolVersion);
            writer.Write(command.CanonicalGeneration.Value);
            writer.Write(command.Tick);
            writer.Write(command.Sequence);
            writer.Write(command.Kind.Value);
            writer.Write((int)command.Scope);
            WriteTarget(writer, command.Target);
            WriteString(writer, command.SourcePeer.Value);
            WriteString(writer, command.CausalKey);
            WriteString(writer, command.RegistryId.Value);
            WriteBytes(writer, command.Payload.ToArray());
        }

        private ONIScheduledCommand ReadCommand(BinaryReader reader)
        {
            int protocolVersion = reader.ReadInt32();
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long tick = reader.ReadInt64();
            long sequence = reader.ReadInt64();
            CommandKind kind = new CommandKind(reader.ReadInt32());
            CommandScope scope = ReadScope(reader);
            SyncTargetId target = ReadTarget(reader, scope);
            LogicalPeerId sourcePeer = new LogicalPeerId(ReadString(reader));
            string causalKey = ReadString(reader);
            RegistryId registryId = new RegistryId(ReadString(reader));
            ImmutablePayload payload = new ImmutablePayload(ReadBytes(reader));
            return new ONIScheduledCommand(
                protocolVersion,
                generation,
                tick,
                sequence,
                kind,
                scope,
                target,
                sourcePeer,
                causalKey,
                payload,
                registryId);
        }

        private CommandRejection ValidateWireInput(ImmutablePayload bytes, SyncRegistry registry)
        {
            if (bytes == null)
                return new CommandRejection(CommandRejectionCode.InvalidWireFormat, "Command bytes are required.");
            if (bytes.Length > MaximumCommandBytes)
                return new CommandRejection(CommandRejectionCode.CommandTooLarge, "Command bytes exceed the configured size limit.");
            if (registry == null)
                throw new ArgumentNullException(nameof(registry));
            return null;
        }

        private CommandRejection Validate(ONIScheduledCommand command, SyncRegistry registry)
        {
            if (command == null)
                return new CommandRejection(CommandRejectionCode.InvalidCommand, "Command is required.");
            if (command.ProtocolVersion != ProtocolCompatibility.Current)
                return new CommandRejection(CommandRejectionCode.UnsupportedSchema, "Protocol version is not supported.");
            if (registry == null)
                throw new ArgumentNullException(nameof(registry));
            if (!registry.TryGet(command.RegistryId, out ISyncRegistration registration))
                return new CommandRejection(
                    CommandRejectionCode.UnknownRegistration,
                    "Registry id is not registered.");
            if (registration.Kind != command.Kind || registration.Scope != command.Scope)
                return new CommandRejection(
                    CommandRejectionCode.RegistrationMismatch,
                    "Registration kind or scope does not match the command.");
            if (command.Payload.Length > registration.MaximumPayloadBytes)
                return new CommandRejection(
                    CommandRejectionCode.CommandTooLarge,
                    "Payload exceeds the registration codec size limit.");
            if (!registration.DecodePayload(command.Payload, out ICommandPayload _, out string error))
                return new CommandRejection(
                    CommandRejectionCode.InvalidPayload,
                    string.IsNullOrWhiteSpace(error) ? "Payload validation failed." : error);
            return null;
        }

        private static void WriteTarget(BinaryWriter writer, SyncTargetId target)
        {
            writer.Write(target.WorldId);
            writer.Write(target.NetId);
            writer.Write(target.LifecycleRevision);
            writer.Write(target.PrefabHash);
            writer.Write(target.CellStart);
            writer.Write(target.CellEnd);
        }

        private static SyncTargetId ReadTarget(BinaryReader reader, CommandScope scope)
        {
            int worldId = reader.ReadInt32();
            long netId = reader.ReadInt64();
            long revision = reader.ReadInt64();
            int prefabHash = reader.ReadInt32();
            int cellStart = reader.ReadInt32();
            int cellEnd = reader.ReadInt32();
            return new SyncTargetId(scope, worldId, netId, revision, prefabHash, cellStart, cellEnd);
        }

        private static CommandScope ReadScope(BinaryReader reader)
        {
            int value = reader.ReadInt32();
            if (!Enum.IsDefined(typeof(CommandScope), value))
                throw new InvalidDataException("Command scope is not defined.");
            return (CommandScope)value;
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length > MaximumStringBytes)
                throw new InvalidDataException("String exceeds canonical command limit.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            return Utf8.GetString(ReadExact(reader, length, MaximumStringBytes));
        }

        private static void WriteBytes(BinaryWriter writer, byte[] bytes)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private byte[] ReadBytes(BinaryReader reader)
        {
            int remainingLimit = MaximumCommandBytes - checked((int)reader.BaseStream.Position);
            return ReadExact(reader, reader.ReadInt32(), remainingLimit);
        }

        private static byte[] ReadExact(BinaryReader reader, int length, int maximumLength)
        {
            if (length < 0 || length > maximumLength)
                throw new InvalidDataException("Length prefix is outside the allowed range.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Length-prefixed value is truncated.");
            return bytes;
        }
    }
}
