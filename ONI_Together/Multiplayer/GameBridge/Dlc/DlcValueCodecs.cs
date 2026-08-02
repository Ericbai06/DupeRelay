using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class DlcProposalCodec<TProposal> : IProposalDecoder<TProposal>
        where TProposal : ICommandProposal
    {
        public ImmutablePayload Encode(TProposal value) => DlcCanonicalValueWire.Encode(value);
        public bool TryDecode(ImmutablePayload value, out TProposal decoded, out string error)
            => DlcCanonicalValueWire.TryDecode(value, out decoded, out error);
    }

    public sealed class DlcCommandCodec<TPayload> : ICommandPayloadCodec<TPayload>
        where TPayload : ICommandPayload
    {
        public int SchemaVersion => DlcCanonicalValueWire.SchemaVersion;
        public int MaximumPayloadBytes => DlcCanonicalValueWire.MaximumBytes;
        public ImmutablePayload Encode(TPayload value) => DlcCanonicalValueWire.Encode(value);
        public bool TryDecode(ImmutablePayload value, out TPayload decoded, out string error)
            => DlcCanonicalValueWire.TryDecode(value, out decoded, out error);
    }

    internal static class DlcCanonicalValueWire
    {
        internal const int SchemaVersion = 1;
        internal const int MaximumBytes = 65536;
        private static readonly JsonSerializerSettings Settings = CreateSettings();

        internal static ImmutablePayload Encode<T>(T value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            byte[] body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, Formatting.None, Settings));
            if (body.Length > MaximumBytes - sizeof(int))
                throw new ArgumentException("Canonical DLC value exceeds the domain limit.", nameof(value));
            byte[] framed = new byte[body.Length + sizeof(int)];
            framed[0] = SchemaVersion;
            Buffer.BlockCopy(body, 0, framed, sizeof(int), body.Length);
            return new ImmutablePayload(framed);
        }

        internal static bool TryDecode<T>(ImmutablePayload encoded, out T value, out string error)
        {
            value = default;
            error = string.Empty;
            if (encoded == null || encoded.Length <= sizeof(int) || encoded.Length > MaximumBytes)
                return Fail("Canonical DLC bytes are missing or oversized.", out value, out error);
            try
            {
                byte[] bytes = encoded.ToArray();
                if (bytes[0] != SchemaVersion || bytes[1] != 0 || bytes[2] != 0 || bytes[3] != 0)
                    throw new JsonSerializationException("Canonical DLC schema is unsupported.");
                string json = Encoding.UTF8.GetString(bytes, sizeof(int), bytes.Length - sizeof(int));
                value = JsonConvert.DeserializeObject<T>(json, Settings);
                if (value == null) throw new JsonSerializationException("Canonical DLC value decoded to null.");
                return true;
            }
            catch (Exception exception) when (exception is JsonException
                || exception is ArgumentException || exception is OverflowException)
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

        private static JsonSerializerSettings CreateSettings() => new()
        {
            ContractResolver = new OrderedContractResolver(),
            ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor,
            Culture = CultureInfo.InvariantCulture,
            DateParseHandling = DateParseHandling.None,
            MissingMemberHandling = MissingMemberHandling.Error,
            NullValueHandling = NullValueHandling.Include,
            TypeNameHandling = TypeNameHandling.None
        };

        private sealed class OrderedContractResolver : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization memberSerialization)
                => base.CreateProperties(type, memberSerialization)
                    .OrderBy(property => property.PropertyName, StringComparer.Ordinal).ToList();
        }
    }
}
