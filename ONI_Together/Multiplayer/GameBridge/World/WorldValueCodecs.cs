using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public interface IWorldProposalCodec<TProposal> : IProposalDecoder<TProposal>
        where TProposal : ICommandProposal
    {
        ImmutablePayload Encode(TProposal proposal);
    }

    public sealed class WorldProposalCodec<TProposal> : IWorldProposalCodec<TProposal>
        where TProposal : ICommandProposal
    {
        public ImmutablePayload Encode(TProposal proposal)
            => WorldCanonicalValueWire.Encode(proposal);

        public bool TryDecode(
            ImmutablePayload proposal,
            out TProposal decoded,
            out string error)
            => WorldCanonicalValueWire.TryDecode(proposal, out decoded, out error);
    }

    public sealed class WorldCommandCodec<TPayload> : ICommandPayloadCodec<TPayload>
        where TPayload : ICommandPayload
    {
        public int SchemaVersion => WorldCanonicalValueWire.SchemaVersionFor<TPayload>();
        public int MaximumPayloadBytes => WorldCanonicalValueWire.MaximumBytes;

        public ImmutablePayload Encode(TPayload payload)
            => WorldCanonicalValueWire.Encode(payload);

        public bool TryDecode(
            ImmutablePayload encoded,
            out TPayload payload,
            out string error)
            => WorldCanonicalValueWire.TryDecode(encoded, out payload, out error);
    }

    internal static class WorldCanonicalValueWire
    {
        internal const int SchemaVersion = 1;
        internal static int SchemaVersionFor<T>()
            => typeof(T) == typeof(ResearchProposal) || typeof(T) == typeof(ResearchCommit)
                || typeof(T) == typeof(GameplaySpeedProposal) || typeof(T) == typeof(GameplaySpeedCommit)
                ? 2 : SchemaVersion;
        internal const int MaximumBytes = 65536;
        private static readonly JsonSerializerSettings Settings = CreateSettings();

        internal static ImmutablePayload Encode<T>(T value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            byte[] body = Encoding.UTF8.GetBytes(
                JsonConvert.SerializeObject(value, Formatting.None, Settings));
            if (body.Length > MaximumBytes - sizeof(int))
                throw new ArgumentException("Canonical value exceeds the domain limit.", nameof(value));
            byte[] framed = new byte[body.Length + sizeof(int)];
            framed[0] = (byte)SchemaVersionFor<T>();
            Buffer.BlockCopy(body, 0, framed, sizeof(int), body.Length);
            return new ImmutablePayload(framed);
        }

        internal static bool TryDecode<T>(
            ImmutablePayload encoded,
            out T value,
            out string error)
        {
            value = default;
            error = string.Empty;
            if (encoded == null || encoded.Length <= sizeof(int)
                || encoded.Length > MaximumBytes)
                return Fail("Canonical value bytes are missing or oversized.", out value, out error);
            try
            {
                byte[] bytes = encoded.ToArray();
                if (bytes[0] != SchemaVersionFor<T>() || bytes[1] != 0 || bytes[2] != 0 || bytes[3] != 0)
                    throw new JsonSerializationException("Canonical value schema is unsupported.");
                string json = Encoding.UTF8.GetString(bytes, sizeof(int), bytes.Length - sizeof(int));
                value = JsonConvert.DeserializeObject<T>(json, Settings);
                if (value == null)
                    throw new JsonSerializationException("Canonical value decoded to null.");
                return true;
            }
            catch (Exception exception) when (
                exception is JsonException
                || exception is ArgumentException
                || exception is OverflowException)
            {
                return Fail(exception.Message, out value, out error);
            }
        }

        private static bool Fail<T>(string detail, out T value, out string error)
        {
            value = default;
            error = detail;
            return false;
        }

        private static JsonSerializerSettings CreateSettings()
            => new()
            {
                ContractResolver = new OrderedValueContractResolver(),
                ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor,
                Culture = CultureInfo.InvariantCulture,
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Double,
                MissingMemberHandling = MissingMemberHandling.Error,
                NullValueHandling = NullValueHandling.Include,
                TypeNameHandling = TypeNameHandling.None
            };

        private sealed class OrderedValueContractResolver : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(
                Type type,
                MemberSerialization memberSerialization)
                => base.CreateProperties(type, memberSerialization)
                    .OrderBy(property => property.PropertyName, StringComparer.Ordinal)
                    .ToList();
        }
    }
}
