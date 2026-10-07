using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Transient presentation data; never part of a command, journal or state hash.</summary>
    public sealed class PlayerPresenceSnapshot
    {
        public ulong ActorId { get; internal set; }
        public bool IsHost { get; private set; }
        public long Sequence { get; internal set; }
        public int WorldId { get; }
        public float CameraX { get; }
        public float CameraY { get; }
        public float CursorX { get; }
        public float CursorY { get; }
        public bool Dragging { get; }
        public float DragStartX { get; }
        public float DragStartY { get; }
        public float DragEndX { get; }
        public float DragEndY { get; }
        public string ActiveTool { get; }
        public string DisplayName { get; }
        public string LastAction { get; private set; } = string.Empty;
        public long ActionSequence { get; private set; }

        public PlayerPresenceSnapshot(int worldId, float cameraX, float cameraY,
            float cursorX, float cursorY, bool dragging, float dragStartX,
            float dragStartY, float dragEndX, float dragEndY,
            string activeTool, string displayName)
        {
            if (!ValidCoordinate(cameraX) || !ValidCoordinate(cameraY)
                || !ValidCoordinate(cursorX) || !ValidCoordinate(cursorY)
                || !ValidCoordinate(dragStartX) || !ValidCoordinate(dragStartY)
                || !ValidCoordinate(dragEndX) || !ValidCoordinate(dragEndY))
                throw new ArgumentOutOfRangeException(nameof(cameraX));
            WorldId = worldId;
            CameraX = cameraX;
            CameraY = cameraY;
            CursorX = cursorX;
            CursorY = cursorY;
            Dragging = dragging;
            DragStartX = dragStartX;
            DragStartY = dragStartY;
            DragEndX = dragEndX;
            DragEndY = dragEndY;
            ActiveTool = Clean(activeTool);
            DisplayName = Clean(displayName);
        }

        private static bool ValidCoordinate(float coordinate)
            => !float.IsNaN(coordinate) && !float.IsInfinity(coordinate)
                && Math.Abs(coordinate) <= 1000000;

        internal bool SamePresentation(PlayerPresenceSnapshot other)
            => other != null && WorldId == other.WorldId
                && CameraX == other.CameraX && CameraY == other.CameraY
                && CursorX == other.CursorX && CursorY == other.CursorY
                && Dragging == other.Dragging && DragStartX == other.DragStartX
                && DragStartY == other.DragStartY && DragEndX == other.DragEndX
                && DragEndY == other.DragEndY && ActiveTool == other.ActiveTool
                && DisplayName == other.DisplayName;

        internal PlayerPresenceSnapshot WithIdentity(ulong actor, long sequence)
        {
            // Coordinates and sanitized strings are immutable; retain them without
            // allocating validation arrays or sanitizing the same strings again.
            var copy = (PlayerPresenceSnapshot)MemberwiseClone();
            copy.ActorId = actor;
            copy.Sequence = sequence;
            return copy;
        }

        internal PlayerPresenceSnapshot WithHost(bool host)
        {
            IsHost = host;
            return this;
        }

        internal PlayerPresenceSnapshot WithAction(string action, long sequence)
        {
            LastAction = Clean(action);
            ActionSequence = sequence;
            return this;
        }

        private static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            bool clean = text.Length <= 48;
            if (clean)
            {
                foreach (char c in text)
                    if (char.IsControl(c) || c == '<' || c == '>') { clean = false; break; }
                if (clean) return text;
            }
            var result = new StringBuilder();
            foreach (char c in text ?? string.Empty)
            {
                if (result.Length == 48) break;
                if (!char.IsControl(c) && c != '<' && c != '>') result.Append(c);
            }
            return result.ToString();
        }
    }

    internal sealed class PlayerPresenceMessage
    {
        internal long Generation;
        internal long ConnectionGeneration;
        internal bool Host;
        internal PlayerPresenceSnapshot Snapshot;
    }

    internal static class PlayerPresenceCodec
    {
        internal const uint Magic = 0x53525050;
        private const int MaximumBytes = 1024;
        internal static bool IsPresence(ImmutablePayload payload)
            => payload != null && payload.StartsWith(Magic);
        internal static ImmutablePayload Encode(PlayerPresenceMessage message)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8);
            PlayerPresenceSnapshot s = message.Snapshot;
            writer.Write(Magic);
            writer.Write((byte)1);
            writer.Write(message.Generation);
            writer.Write(message.ConnectionGeneration);
            writer.Write(message.Host);
            writer.Write(s.ActorId);
            writer.Write(s.Sequence);
            writer.Write(s.WorldId);
            writer.Write(s.CameraX); writer.Write(s.CameraY);
            writer.Write(s.CursorX); writer.Write(s.CursorY);
            writer.Write(s.Dragging);
            writer.Write(s.DragStartX); writer.Write(s.DragStartY);
            writer.Write(s.DragEndX); writer.Write(s.DragEndY);
            writer.Write(s.ActiveTool); writer.Write(s.DisplayName);
            writer.Write(s.LastAction); writer.Write(s.ActionSequence);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }
        internal static bool TryDecode(ImmutablePayload bytes, out PlayerPresenceMessage message)
        {
            message = null;
            if (bytes == null || bytes.Length > MaximumBytes) return false;
            try
            {
                using var stream = new MemoryStream(bytes.ToArray(), false);
                using var reader = new BinaryReader(stream, new UTF8Encoding(false, true));
                if (reader.ReadUInt32() != Magic || reader.ReadByte() != 1) return false;
                long generation = reader.ReadInt64();
                long connection = reader.ReadInt64();
                byte hostFlag = reader.ReadByte();
                ulong actor = reader.ReadUInt64();
                long sequence = reader.ReadInt64();
                int world = reader.ReadInt32();
                float cameraX = reader.ReadSingle(), cameraY = reader.ReadSingle();
                float cursorX = reader.ReadSingle(), cursorY = reader.ReadSingle();
                byte dragFlag = reader.ReadByte();
                var snapshot = new PlayerPresenceSnapshot(world, cameraX, cameraY,
                    cursorX, cursorY, dragFlag == 1, reader.ReadSingle(),
                    reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                    reader.ReadString(), reader.ReadString()).WithIdentity(actor, sequence);
                snapshot.WithAction(reader.ReadString(), reader.ReadInt64()).WithHost(hostFlag == 1);
                if (snapshot.ActionSequence < 0 || stream.Position != stream.Length || generation <= 0
                    || sequence <= 0 || connection < 0 || hostFlag > 1 || dragFlag > 1)
                    return false;
                message = new PlayerPresenceMessage { Generation = generation,
                    ConnectionGeneration = connection, Host = hostFlag == 1,
                    Snapshot = snapshot };
                return true;
            }
            catch (Exception error) when (error is IOException || error is ArgumentException || error is FormatException)
            { return false; }
        }
    }

    internal sealed class PlayerPresenceStore
    {
        internal const double ExpirySeconds = 3;
        private sealed class Entry
        {
            internal PlayerPresenceMessage Message;
            internal double ReceivedAt;
        }
        private readonly Dictionary<(bool Host, ulong Actor), Entry> _entries = new Dictionary<(bool, ulong), Entry>();
        internal bool Accept(PlayerPresenceMessage message, double now)
        {
            var actor = (message.Host, message.Snapshot.ActorId);
            if (_entries.TryGetValue(actor, out Entry old)
                && (message.ConnectionGeneration < old.Message.ConnectionGeneration
                    || (message.ConnectionGeneration == old.Message.ConnectionGeneration
                        && message.Snapshot.Sequence <= old.Message.Snapshot.Sequence)))
                return false;
            _entries[actor] = new Entry { Message = message, ReceivedAt = now };
            return true;
        }
        internal IReadOnlyList<PlayerPresenceSnapshot> Read(double now,
            Func<PlayerPresenceMessage, bool> connected)
        {
            var result = new List<PlayerPresenceSnapshot>();
            var expired = new List<(bool, ulong)>();
            foreach (var pair in _entries)
                if (!connected(pair.Value.Message)) expired.Add(pair.Key);
                else if (now - pair.Value.ReceivedAt <= ExpirySeconds)
                    result.Add(pair.Value.Message.Snapshot);
            foreach (var actor in expired) _entries.Remove(actor);
            result.Sort((left, right) => left.IsHost == right.IsHost
                ? left.ActorId.CompareTo(right.ActorId) : left.IsHost ? -1 : 1);
            return result;
        }
        internal void Clear() => _entries.Clear();
    }

    public static class PlayerPresenceService
    {
        private static Transport.NetworkPlayerPresenceChannel _channel;
        internal static void Bind(Transport.NetworkPlayerPresenceChannel channel) => _channel = channel;
        public static void RecordLocalAction(string proposalId) => _channel?.RecordLocalAction(proposalId);
        public static bool Publish(PlayerPresenceSnapshot snapshot) => _channel?.Publish(snapshot) == true;
        public static IReadOnlyList<PlayerPresenceSnapshot> ReadRemote()
            => _channel?.ReadRemote() ?? Array.Empty<PlayerPresenceSnapshot>();
    }
}
