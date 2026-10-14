using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class NativeIngress
    {
        private const uint EnvelopeMagic = 0x334e3350;
        private const byte EnvelopeVersion = 1;
        private const int VersionOffset = sizeof(uint);
        private const int CategoryOffset = VersionOffset + sizeof(byte);
        private const int BodyLengthOffset = CategoryOffset + sizeof(byte);
        private const int HeaderBytes = BodyLengthOffset + sizeof(int);
        private const int MaximumCanonicalBodyBytes =
            WirePayload.MaximumPayloadBytes - HeaderBytes;

        private const uint SessionControlMagic = 0x53503331;
        private const uint AuthorityMagic = 0x46494e4f;
        private const uint ClientIntentMagic = 0x544e4943;
        // The Ready category carries all three legs of the handoff, each with
        // its own codec magic. Only the committed one was recognised here, so
        // the two the host sends earlier -- prepared, and the client's
        // acknowledgement -- could not be framed at all and every send of them
        // was rejected before it reached a carrier.
        private const uint ReadyPreparedMagic = 0x44525052;
        private const uint ReadyPreparedAckMagic = 0x4b415052;
        private const uint ReadyCommittedMagic = 0x59445243;
        private const uint SnapshotTransferMagic = 0x54534e50;

        private readonly ICanonicalWireIngress _target;

        public NativeIngress(ICanonicalWireIngress target)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public static bool TryEncode(
            WirePayload payload,
            out byte[] nativeWire)
        {
            nativeWire = null;
            if (payload == null) return false;
            ImmutablePayload body = payload.CanonicalBytes;
            if (body.Length < sizeof(uint) || body.Length > MaximumCanonicalBodyBytes
                || !TryDeriveWireCategory(body, out WirePayloadCategory derived)
                || payload.Category != derived) return false;

            nativeWire = new byte[HeaderBytes + body.Length];
            WriteUInt32(nativeWire, 0, EnvelopeMagic);
            nativeWire[VersionOffset] = EnvelopeVersion;
            nativeWire[CategoryOffset] = (byte)payload.Category;
            WriteInt32(nativeWire, BodyLengthOffset, body.Length);
            body.CopyTo(nativeWire, HeaderBytes);
            return true;
        }

        public CanonicalWireIngressResult Dispatch(
            byte[] nativeWire,
            TrustedTransportIdentity source)
        {
            if (!HasTrustedIdentity(source)
                || !TryDecode(nativeWire, out WirePayload payload))
            {
                return CanonicalWireIngressResult.Rejected;
            }
            return _target.Receive(payload.CanonicalBytes, source);
        }

        private static bool TryDecode(
            byte[] nativeWire,
            out WirePayload payload)
        {
            payload = null;
            if (nativeWire == null || nativeWire.Length < HeaderBytes
                || nativeWire.Length > WirePayload.MaximumPayloadBytes
                || ReadUInt32(nativeWire, 0) != EnvelopeMagic
                || nativeWire[VersionOffset] != EnvelopeVersion
                || !TryReadCategory(
                    nativeWire[CategoryOffset],
                    out WirePayloadCategory category))
            {
                return false;
            }
            int bodyLength = ReadInt32(nativeWire, BodyLengthOffset);
            if (bodyLength <= 0 || bodyLength > MaximumCanonicalBodyBytes
                || nativeWire.Length != HeaderBytes + bodyLength)
            {
                return false;
            }
            // Check the bounded wire slice before hashing or copying its body.
            // The immutable constructor then makes the single owned copy.
            if (bodyLength < sizeof(uint)
                || !TryDeriveCategory(ReadUInt32(nativeWire, HeaderBytes), out var derived)
                || category != derived) return false;
            return WirePayload.TryCreate(category,
                new ImmutablePayload(nativeWire, HeaderBytes, bodyLength), out payload);
        }

        private static bool HasTrustedIdentity(TrustedTransportIdentity source)
            => source != null
                && source.AuthenticatedSenderId != 0
                && source.ConnectionGeneration > 0
                && source.SessionEpoch >= 0;

        /// <summary>
        /// The wire category a canonical body belongs to, read off its own
        /// codec magic.
        /// </summary>
        /// <remarks>
        /// The egress that dispatches a peer-targeted message cannot assume the
        /// category: it carries authority frames and Ready handoff messages
        /// alike, and stamping everything Authority made the framing reject the
        /// Ready ones -- the body's magic and the declared category disagreed,
        /// so the send failed before reaching a carrier.
        /// </remarks>
        public static bool TryDeriveWireCategory(
            ONI_Together.Multiplayer.Common.Protocol.ImmutablePayload body,
            out WirePayloadCategory category)
        {
            category = default;
            return body != null
                && body.TryReadUInt32LittleEndian(0, out uint magic)
                && TryDeriveCategory(magic, out category);
        }

        private static bool TryDeriveCategory(
            uint magic,
            out WirePayloadCategory category)
        {
            category = default;
            category = magic switch
            {
                SessionControlMagic => WirePayloadCategory.SessionControl,
                PhysicalGridCorrectionCodec.Magic => WirePayloadCategory.SessionControl,
                RoomReloadCodec.ControlMagic => WirePayloadCategory.SessionControl,
                RoomReloadCodec.SnapshotMagic => WirePayloadCategory.SnapshotTransfer,
                AuthorityMagic => WirePayloadCategory.Authority,
                ClientIntentMagic => WirePayloadCategory.ClientIntent,
                ReadyPreparedMagic => WirePayloadCategory.Ready,
                ReadyPreparedAckMagic => WirePayloadCategory.Ready,
                ReadyCommittedMagic => WirePayloadCategory.Ready,
                SnapshotTransferMagic => WirePayloadCategory.SnapshotTransfer,
                Presentation.PlayerPresenceCodec.Magic => WirePayloadCategory.Presence,
                Chat.RoomChatCodec.Magic => WirePayloadCategory.Chat,
                _ => default
            };
            return category != default;
        }

        private static bool TryReadCategory(
            byte value,
            out WirePayloadCategory category)
        {
            category = (WirePayloadCategory)value;
            return category is WirePayloadCategory.SessionControl
                or WirePayloadCategory.Authority
                or WirePayloadCategory.ClientIntent
                or WirePayloadCategory.Ready
                or WirePayloadCategory.SnapshotTransfer
                or WirePayloadCategory.Presence
                or WirePayloadCategory.Chat;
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
