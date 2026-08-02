using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class P13NativeIngress
    {
        private const uint EnvelopeMagic = 0x334e3350;
        private const byte EnvelopeVersion = 1;
        private const int VersionOffset = sizeof(uint);
        private const int CategoryOffset = VersionOffset + sizeof(byte);
        private const int BodyLengthOffset = CategoryOffset + sizeof(byte);
        private const int HeaderBytes = BodyLengthOffset + sizeof(int);
        private const int MaximumCanonicalBodyBytes =
            P13WirePayload.MaximumPayloadBytes - HeaderBytes;

        private const uint SessionControlMagic = 0x53503331;
        private const uint AuthorityMagic = 0x46494e4f;
        private const uint ClientIntentMagic = 0x544e4943;
        private const uint ReadyCommittedMagic = 0x59445243;

        private readonly IP13CanonicalWireIngress _target;

        public P13NativeIngress(IP13CanonicalWireIngress target)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public static bool TryEncode(
            P13WirePayload payload,
            out byte[] nativeWire)
        {
            nativeWire = null;
            if (payload == null) return false;
            byte[] body = payload.CanonicalBytes.ToArray();
            if (!IsCategoryBodyMatch(payload.Category, body)) return false;

            nativeWire = new byte[HeaderBytes + body.Length];
            WriteUInt32(nativeWire, 0, EnvelopeMagic);
            nativeWire[VersionOffset] = EnvelopeVersion;
            nativeWire[CategoryOffset] = (byte)payload.Category;
            WriteInt32(nativeWire, BodyLengthOffset, body.Length);
            Buffer.BlockCopy(body, 0, nativeWire, HeaderBytes, body.Length);
            return true;
        }

        public P13CanonicalWireIngressResult Dispatch(
            byte[] nativeWire,
            TrustedTransportIdentity source)
        {
            if (!HasTrustedIdentity(source)
                || !TryDecode(nativeWire, out P13WirePayload payload))
            {
                return P13CanonicalWireIngressResult.Rejected;
            }
            return _target.Receive(payload.CanonicalBytes, source);
        }

        private static bool TryDecode(
            byte[] nativeWire,
            out P13WirePayload payload)
        {
            payload = null;
            if (nativeWire == null || nativeWire.Length < HeaderBytes
                || nativeWire.Length > P13WirePayload.MaximumPayloadBytes
                || ReadUInt32(nativeWire, 0) != EnvelopeMagic
                || nativeWire[VersionOffset] != EnvelopeVersion
                || !TryReadCategory(
                    nativeWire[CategoryOffset],
                    out P13WirePayloadCategory category))
            {
                return false;
            }
            int bodyLength = ReadInt32(nativeWire, BodyLengthOffset);
            if (bodyLength <= 0 || bodyLength > MaximumCanonicalBodyBytes
                || nativeWire.Length != HeaderBytes + bodyLength)
            {
                return false;
            }
            byte[] body = new byte[bodyLength];
            Buffer.BlockCopy(nativeWire, HeaderBytes, body, 0, bodyLength);
            return IsCategoryBodyMatch(category, body)
                && P13WirePayload.TryCreate(
                    category, new ImmutablePayload(body), out payload);
        }

        private static bool HasTrustedIdentity(TrustedTransportIdentity source)
            => source != null
                && source.AuthenticatedSenderId != 0
                && source.ConnectionGeneration > 0
                && source.SessionEpoch >= 0;

        private static bool IsCategoryBodyMatch(
            P13WirePayloadCategory category,
            byte[] body)
            => body != null && body.Length >= sizeof(uint)
                && body.Length <= MaximumCanonicalBodyBytes
                && TryDeriveCategory(body, out P13WirePayloadCategory derived)
                && derived == category;

        private static bool TryDeriveCategory(
            byte[] body,
            out P13WirePayloadCategory category)
        {
            category = default;
            if (body == null || body.Length < sizeof(uint)) return false;
            category = ReadUInt32(body, 0) switch
            {
                SessionControlMagic => P13WirePayloadCategory.SessionControl,
                AuthorityMagic => P13WirePayloadCategory.Authority,
                ClientIntentMagic => P13WirePayloadCategory.ClientIntent,
                ReadyCommittedMagic => P13WirePayloadCategory.Ready,
                _ => default
            };
            return category != default;
        }

        private static bool TryReadCategory(
            byte value,
            out P13WirePayloadCategory category)
        {
            category = (P13WirePayloadCategory)value;
            return category is P13WirePayloadCategory.SessionControl
                or P13WirePayloadCategory.Authority
                or P13WirePayloadCategory.ClientIntent
                or P13WirePayloadCategory.Ready;
        }

        private static int ReadInt32(byte[] bytes, int offset)
            => unchecked((int)ReadUInt32(bytes, offset));

        private static uint ReadUInt32(byte[] bytes, int offset)
            => (uint)bytes[offset]
                | ((uint)bytes[offset + 1] << 8)
                | ((uint)bytes[offset + 2] << 16)
                | ((uint)bytes[offset + 3] << 24);

        private static void WriteInt32(byte[] bytes, int offset, int value)
            => WriteUInt32(bytes, offset, unchecked((uint)value));

        private static void WriteUInt32(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
            bytes[offset + 2] = (byte)(value >> 16);
            bytes[offset + 3] = (byte)(value >> 24);
        }
    }
}
