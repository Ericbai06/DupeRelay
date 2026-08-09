using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Control
{
    public sealed class ClientIntentEnvelope
    {
        public ProposalRegistryId ProposalId { get; }
        public string CausalKey { get; }
        public ImmutablePayload ProposalBytes { get; }

        public ClientIntentEnvelope(
            ProposalRegistryId proposalId,
            string causalKey,
            ImmutablePayload proposalBytes)
        {
            ClientIntent intent = new ClientIntent(proposalId, causalKey, proposalBytes);
            ProposalId = intent.ProposalId;
            CausalKey = intent.CausalKey;
            ProposalBytes = new ImmutablePayload(intent.ProposalBytes.ToArray());
        }

        public static ClientIntentEnvelope FromIntent(ClientIntent intent)
        {
            if (intent == null) throw new ArgumentNullException(nameof(intent));
            return new ClientIntentEnvelope(intent.ProposalId, intent.CausalKey, intent.ProposalBytes);
        }

        public ClientIntent ToIntent()
            => new ClientIntent(ProposalId, CausalKey, ProposalBytes);
    }

    public sealed class ClientIntentEnvelopeCodec
    {
        private const uint Magic = 0x544e4943;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        public int SchemaVersion { get; }
        public int MaximumProposalBytes { get; }
        public int MaximumEnvelopeBytes { get; }

        public ClientIntentEnvelopeCodec(
            int schemaVersion,
            int maximumProposalBytes,
            int maximumEnvelopeBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumProposalBytes <= 0
                || maximumProposalBytes
                    > CanonicalWireProtocol.MaximumClientProposalBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumProposalBytes));
            if (maximumEnvelopeBytes <= maximumProposalBytes
                || maximumEnvelopeBytes
                    > CanonicalWireProtocol.MaximumRegularEnvelopeBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumEnvelopeBytes));
            SchemaVersion = schemaVersion;
            MaximumProposalBytes = maximumProposalBytes;
            MaximumEnvelopeBytes = maximumEnvelopeBytes;
        }

        public ImmutablePayload Encode(ClientIntentEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            byte[] proposalId = Utf8.GetBytes(envelope.ProposalId.Value);
            byte[] causalKey = Utf8.GetBytes(envelope.CausalKey);
            byte[] proposal = envelope.ProposalBytes.ToArray();
            if (proposal.Length == 0 || proposal.Length > MaximumProposalBytes)
                throw new ArgumentException("Proposal bytes are absent or oversized.", nameof(envelope));
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Utf8, true))
            {
                writer.Write(Magic);
                writer.Write(ProtocolCompatibility.Current);
                writer.Write(SchemaVersion);
                WriteBytes(writer, proposalId);
                WriteBytes(writer, causalKey);
                WriteBytes(writer, proposal);
                writer.Flush();
                if (stream.Length > MaximumEnvelopeBytes)
                    throw new ArgumentException("Client intent envelope exceeds its limit.", nameof(envelope));
                return new ImmutablePayload(stream.ToArray());
            }
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ClientIntentEnvelope envelope,
            out string failure)
        {
            envelope = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > MaximumEnvelopeBytes)
                    throw new InvalidDataException("Client intent envelope is absent or oversized.");
                using (MemoryStream stream = new MemoryStream(canonicalBytes.ToArray(), false))
                using (BinaryReader reader = new BinaryReader(stream, Utf8, true))
                {
                    if (reader.ReadUInt32() != Magic) throw new InvalidDataException("Client intent magic does not match.");
                    if (reader.ReadInt32() != ProtocolCompatibility.Current)
                        throw new InvalidDataException("Client intent protocol is unsupported.");
                    if (reader.ReadInt32() != SchemaVersion)
                        throw new InvalidDataException("Client intent schema is unsupported.");
                    string proposalId = ReadString(
                        reader,
                        CanonicalWireProtocol
                            .MaximumProposalRegistryIdCharacters,
                        CanonicalWireProtocol
                            .MaximumProposalRegistryIdUtf8Bytes);
                    string causalKey = ReadString(
                        reader,
                        CanonicalWireProtocol
                            .MaximumClientIntentCausalKeyCharacters,
                        CanonicalWireProtocol
                            .MaximumClientIntentCausalKeyUtf8Bytes);
                    byte[] proposal = ReadBytes(reader, MaximumProposalBytes, "proposal");
                    if (stream.Position != stream.Length)
                        throw new InvalidDataException("Client intent envelope has trailing bytes.");
                    envelope = new ClientIntentEnvelope(new ProposalRegistryId(proposalId),
                        causalKey, new ImmutablePayload(proposal));
                    return true;
                }
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                failure = exception.Message;
                return false;
            }
        }

        private static void WriteBytes(BinaryWriter writer, byte[] bytes)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(
            BinaryReader reader,
            int maximumCharacters,
            int maximumBytes)
        {
            byte[] bytes = ReadBytes(reader, maximumBytes, "string");
            string value = Utf8.GetString(bytes);
            if (value.Length > maximumCharacters)
                throw new InvalidDataException(
                    "Client intent string exceeds its character limit.");
            return value;
        }

        private static byte[] ReadBytes(BinaryReader reader, int maximumBytes, string field)
        {
            int length = reader.ReadInt32();
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > maximumBytes || length > remaining)
                throw new InvalidDataException("Client intent " + field + "length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException("Client intent " + field + "is truncated.");
            return bytes;
        }
    }
}
