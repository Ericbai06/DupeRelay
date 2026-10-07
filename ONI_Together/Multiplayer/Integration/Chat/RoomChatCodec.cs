using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Chat
{
    internal enum RoomChatKind : byte { Start = 1, Request = 2, Publish = 3, Reject = 4, Acknowledge = 5 }
    internal sealed class RoomChatPacket
    {
        internal RoomChatKind Kind;
        internal string RoomId;
        internal long Head, Oldest, Handshake;
        internal string Recipient;
        internal RoomChatMessage Message;
        internal string Error;
    }
    internal static class RoomChatCodec
    {
        internal const uint Magic = 0x54414843;
        internal const int MaximumBytes = 6144;
        internal static bool IsChat(ImmutablePayload bytes) => bytes != null && bytes.StartsWith(Magic);
        internal static ImmutablePayload Encode(RoomChatPacket packet)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, RoomChatValidation.Utf8);
            writer.Write(Magic); writer.Write((byte)1); writer.Write((byte)packet.Kind);
            writer.Write(packet.RoomId);
            if (packet.Kind == RoomChatKind.Start) { writer.Write(packet.Head); writer.Write(packet.Oldest); writer.Write(packet.Recipient); writer.Write(packet.Handshake); }
            else if (packet.Kind == RoomChatKind.Acknowledge) { writer.Write(packet.Head); writer.Write(packet.Handshake); }
            else
            {
                writer.Write(packet.Message.RequestId); writer.Write(packet.Message.Text ?? string.Empty);
                if (packet.Kind == RoomChatKind.Publish)
                {
                    RoomChatMessage m = packet.Message;
                    writer.Write(m.Sequence); writer.Write(m.SenderId); writer.Write(m.SenderName);
                    writer.Write(m.Host); writer.Write(m.TimestampUtc);
                }
                if (packet.Kind == RoomChatKind.Reject) writer.Write(packet.Error);
            }
            writer.Flush();
            if (stream.Length > MaximumBytes) throw new ArgumentException("Chat packet exceeds its wire limit.");
            var bytes = new ImmutablePayload(stream.ToArray());
            if (!TryDecode(bytes, out _)) throw new ArgumentException("Invalid chat packet.");
            return bytes;
        }
        internal static bool TryDecode(ImmutablePayload bytes, out RoomChatPacket packet)
        {
            packet = null;
            if (bytes == null || bytes.Length > MaximumBytes) return false;
            try
            {
                using var stream = new MemoryStream(bytes.ToArray(), false);
                using var reader = new BinaryReader(stream, RoomChatValidation.Utf8);
                if (reader.ReadUInt32() != Magic || reader.ReadByte() != 1) return false;
                var p = new RoomChatPacket { Kind = (RoomChatKind)reader.ReadByte(), RoomId = ReadString(reader, 32) };
                if (!RoomChatValidation.RoomId(p.RoomId)) return false;
                if (p.Kind == RoomChatKind.Start)
                {
                    p.Head = reader.ReadInt64(); p.Oldest = reader.ReadInt64(); p.Recipient = ReadString(reader, 20); p.Handshake = reader.ReadInt64();
                    if (!ulong.TryParse(p.Recipient, out ulong recipient) || recipient == 0) return false;
                    if (p.Handshake <= 0 || p.Head < 0 || p.Oldest < 1 || p.Oldest > p.Head + 1) return false;
                }
                else if (p.Kind == RoomChatKind.Acknowledge)
                { p.Head = reader.ReadInt64(); p.Handshake = reader.ReadInt64(); if (p.Head < 0 || p.Handshake <= 0) return false; }
                else
                {
                    p.Message = new RoomChatMessage { RequestId = ReadString(reader, 64), Text = ReadString(reader, 4096) };
                    if (!RoomChatValidation.RequestId(p.Message.RequestId)) return false;
                    if (p.Kind == RoomChatKind.Publish)
                    {
                        var m = p.Message;
                        m.Sequence = reader.ReadInt64(); m.SenderId = ReadString(reader, 20); m.SenderName = ReadString(reader, 384);
                        byte host = reader.ReadByte(); m.Host = host == 1; m.TimestampUtc = ReadString(reader, 96);
                        if (m.Sequence <= 0 || host > 1 || m.SenderName.Length > 96
                            || (m.Host ? m.SenderId != "host" : !ulong.TryParse(m.SenderId, out ulong actor) || actor == 0)
                            || !System.DateTime.TryParse(m.TimestampUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out _)) return false;
                    }
                    else if (p.Kind == RoomChatKind.Reject)
                    { p.Error = ReadString(reader, 64); if (p.Error.Length > 64) return false; }
                    else if (p.Kind != RoomChatKind.Request) return false;
                    if (p.Kind != RoomChatKind.Reject && !RoomChatValidation.Text(p.Message.Text)) return false;
                }
                if (stream.Position != stream.Length) return false;
                packet = p; return true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is FormatException) { return false; }
        }
        private static string ReadString(BinaryReader reader, int maximumBytes)
        {
            uint length = 0;
            for (int shift = 0; shift <= 28; shift += 7)
            {
                byte part = reader.ReadByte();
                if (shift == 28 && part > 7) throw new FormatException("Invalid chat string length.");
                length |= (uint)(part & 127) << shift;
                if ((part & 128) == 0)
                {
                    if (length > maximumBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
                        throw new FormatException("Chat string exceeds its bounded field.");
                    byte[] bytes = reader.ReadBytes((int)length);
                    return RoomChatValidation.Utf8.GetString(bytes);
                }
            }
            throw new FormatException("Invalid chat string length.");
        }

    }
}
