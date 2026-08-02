using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class EntityLifecycleCommandCodec : IEntityLifecycleCommandCodec
    {
        public const int CurrentSchemaVersion = 1;
        public const int MaximumBytes = 65536;

        public int SchemaVersion => CurrentSchemaVersion;
        public int MaximumPayloadBytes => MaximumBytes;

        public ImmutablePayload Encode(EntityLifecycleCommand payload)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (payload.DescriptorPayload.Length > MaximumDescriptorBytes)
                throw new ArgumentException(
                    "Entity lifecycle descriptor payload is oversized.", nameof(payload));

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(CurrentSchemaVersion);
            writer.Write((int)payload.Operation);
            writer.Write(payload.Identity.NetId);
            writer.Write(payload.Identity.Revision);
            writer.Write((int)payload.Identity.Descriptor.Family);
            writer.Write(payload.Identity.Descriptor.PrefabHash);
            writer.Write(payload.Identity.Descriptor.WorldId);
            byte[] descriptor = payload.DescriptorPayload.ToArray();
            writer.Write(descriptor.Length);
            writer.Write(descriptor);
            writer.Flush();
            if (stream.Length > MaximumBytes)
                throw new ArgumentException(
                    "Entity lifecycle command payload is oversized.", nameof(payload));
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload encoded,
            out EntityLifecycleCommand payload,
            out string error)
        {
            payload = null;
            error = string.Empty;
            if (encoded == null || encoded.Length > MaximumBytes)
                return Fail("Entity lifecycle command bytes are missing or oversized.", out error);

            try
            {
                using var stream = new MemoryStream(encoded.ToArray(), writable: false);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != CurrentSchemaVersion)
                    throw new InvalidDataException(
                        "Entity lifecycle command schema is unsupported.");

                EntityLifecycleOperation operation = ReadOperation(reader);
                long netId = reader.ReadInt64();
                long revision = reader.ReadInt64();
                EntityFamily family = ReadFamily(reader);
                int prefabHash = reader.ReadInt32();
                int worldId = reader.ReadInt32();
                int descriptorLength = reader.ReadInt32();
                if (descriptorLength < 0 || descriptorLength > MaximumDescriptorBytes)
                    throw new InvalidDataException(
                        "Entity lifecycle descriptor payload length is invalid.");
                byte[] descriptor = reader.ReadBytes(descriptorLength);
                if (descriptor.Length != descriptorLength)
                    throw new EndOfStreamException();
                if (stream.Position != stream.Length)
                    throw new InvalidDataException(
                        "Entity lifecycle command has trailing bytes.");

                var identity = new EntityLifecycleIdentity(
                    netId,
                    revision,
                    new EntityAllocationDescriptor(family, prefabHash, worldId));
                payload = new EntityLifecycleCommand(
                    operation,
                    identity,
                    new ImmutablePayload(descriptor));
                return true;
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ArgumentException
                || exception is OverflowException)
            {
                payload = null;
                error = exception.Message;
                return false;
            }
        }

        private static int MaximumDescriptorBytes
            => MaximumBytes - (sizeof(int) * 6) - (sizeof(long) * 2);

        private static EntityLifecycleOperation ReadOperation(BinaryReader reader)
        {
            int value = reader.ReadInt32();
            if (!Enum.IsDefined(typeof(EntityLifecycleOperation), value))
                throw new InvalidDataException(
                    "Entity lifecycle command operation is unsupported.");
            return (EntityLifecycleOperation)value;
        }

        private static EntityFamily ReadFamily(BinaryReader reader)
        {
            int value = reader.ReadInt32();
            if (!Enum.IsDefined(typeof(EntityFamily), value))
                throw new InvalidDataException(
                    "Entity lifecycle command family is unsupported.");
            return (EntityFamily)value;
        }

        private static bool Fail(string detail, out string error)
        {
            error = detail;
            return false;
        }
    }
}
