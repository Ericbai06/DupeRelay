using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class ExecutableTickStartCodec
    {
        private const uint Magic = 0x31534746;
        private readonly TickStartFrameCodec _tickStart;
        private readonly CommandCodec _command;
        private readonly SyncRegistry _executions;

        public ExecutableTickStartCodec(
            TickStartFrameCodec tickStart,
            CommandCodec command,
            SyncRegistry executions)
        {
            _tickStart = tickStart ?? throw new ArgumentNullException(nameof(tickStart));
            _command = command ?? throw new ArgumentNullException(nameof(command));
            _executions = executions ?? throw new ArgumentNullException(nameof(executions));
        }

        public ImmutablePayload Encode(
            TickStartFrame start,
            ONIScheduledCommand command)
        {
            ValidateCut(start, command);
            ImmutablePayload startBytes = _tickStart.Encode(start);
            ImmutablePayload commandBytes = _command.Encode(command, _executions);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            writer.Write(ProtocolCompatibility.Current);
            WritePayload(writer, startBytes);
            writer.Write(1);
            WritePayload(writer, commandBytes);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload payload,
            out TickStartFrame start,
            out ONIScheduledCommand command,
            out string failure)
        {
            start = null;
            command = null;
            failure = string.Empty;
            try
            {
                using var stream = new MemoryStream(payload.ToArray(), false);
                using var reader = new BinaryReader(stream);
                if (reader.ReadUInt32() != Magic
                    || reader.ReadInt32() != ProtocolCompatibility.Current)
                    throw new InvalidDataException(
                        "Executable tick-start header is invalid.");
                if (!_tickStart.TryDecode(
                        ReadPayload(reader),
                        out start,
                        out string startFailure))
                    throw new InvalidDataException(startFailure);
                if (reader.ReadInt32() != 1)
                    throw new InvalidDataException(
                        "Executable tick-start must carry exactly one command.");
                if (!_command.TryDecode(
                        ReadPayload(reader),
                        _executions,
                        out command,
                        out CommandRejection rejection))
                    throw new InvalidDataException(rejection?.ToString());
                if (stream.Position != stream.Length
                    || !IsExactCut(start, command))
                    throw new InvalidDataException(
                        "Executable tick-start command does not match its frontier.");
                return true;
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ArgumentException
                || exception is EndOfStreamException)
            {
                start = null;
                command = null;
                failure = exception.Message;
                return false;
            }
        }

        private static void WritePayload(
            BinaryWriter writer,
            ImmutablePayload payload)
        {
            byte[] bytes = payload.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static void ValidateCut(
            TickStartFrame start,
            ONIScheduledCommand command)
        {
            if (!IsExactCut(start, command))
                throw new ArgumentException(
                    "Executable tick-start requires exactly one global ControlCut command.",
                    nameof(command));
        }

        private static bool IsExactCut(
            TickStartFrame start,
            ONIScheduledCommand command)
            => start != null
                && command != null
                && command.CanonicalGeneration == start.CanonicalGeneration
                && command.Tick == start.Tick
                && command.Sequence == start.ExecutableThroughSequence
                && command.Kind == CommandKind.ControlCut
                && command.Scope == CommandScope.Global
                && command.Target.Equals(SyncTargetId.Global())
                && command.SourcePeer.Equals(LogicalPeerId.HostSystem)
                && command.RegistryId.Equals(
                    ControlCommandContracts.CutRegistrationId);

        private static ImmutablePayload ReadPayload(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > P13SessionControlValues.MaximumControlBytes)
                throw new InvalidDataException(
                    "Executable tick-start payload length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return new ImmutablePayload(bytes);
        }
    }
}
