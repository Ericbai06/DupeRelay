using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public enum RocketSettingsTarget : byte
	{
		DestinationSelector,
		ControlStation
	}

	public sealed class RocketSettingsPacketData
	{
		internal const int MaxCoordinate = 1024;

		public RocketSettingsTarget TargetKind;
		public int TargetNetId;
		public ulong TargetLifecycleRevision;
		public bool HasDestination;
		public int DestinationQ;
		public int DestinationR;
		public bool HasPad;
		public int PadNetId;
		public bool Repeat;
		public bool RestrictWhenGrounded;

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid rocket settings payload");

			writer.Write((byte)TargetKind);
			writer.Write(TargetNetId);
			writer.Write(TargetLifecycleRevision);
			writer.Write(HasDestination);
			writer.Write(DestinationQ);
			writer.Write(DestinationR);
			writer.Write(HasPad);
			writer.Write(PadNetId);
			writer.Write(Repeat);
			writer.Write(RestrictWhenGrounded);
		}

		internal static RocketSettingsPacketData Deserialize(BinaryReader reader)
		{
			var data = new RocketSettingsPacketData
			{
				TargetKind = (RocketSettingsTarget)reader.ReadByte(),
				TargetNetId = reader.ReadInt32(),
				TargetLifecycleRevision = reader.ReadUInt64(),
				HasDestination = reader.ReadBoolean(),
				DestinationQ = reader.ReadInt32(),
				DestinationR = reader.ReadInt32(),
				HasPad = reader.ReadBoolean(),
				PadNetId = reader.ReadInt32(),
				Repeat = reader.ReadBoolean(),
				RestrictWhenGrounded = reader.ReadBoolean(),
			};
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid rocket settings payload");
			return data;
		}

		internal bool IsWireValid()
		{
			if (TargetNetId == 0 || TargetKind > RocketSettingsTarget.ControlStation)
				return false;
			if (TargetKind == RocketSettingsTarget.ControlStation)
				return !HasDestination && DestinationQ == 0 && DestinationR == 0
				       && !HasPad && PadNetId == 0 && !Repeat;
			if (RestrictWhenGrounded)
				return false;
			if (!HasDestination && HasPad)
				return false;
			if (HasDestination && !CoordinateWithinBounds(DestinationQ, DestinationR))
				return false;
			if (HasPad && PadNetId == 0)
				return false;
			return TargetLifecycleRevision != 0;
		}

		internal static bool CoordinateWithinBounds(int q, int r)
			=> q >= -MaxCoordinate && q <= MaxCoordinate &&
			   r >= -MaxCoordinate && r <= MaxCoordinate;

#if DEBUG
		internal string CanonicalEvidenceState()
			=> $"target={(byte)TargetKind},{TargetNetId},{TargetLifecycleRevision}|" +
				$"destination={HasDestination},{DestinationQ},{DestinationR}|" +
				$"pad={HasPad},{PadNetId}|repeat={Repeat}|restrict={RestrictWhenGrounded}";
#endif
	}

	public sealed class RocketSettingsRequestPacket :
		IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public RocketSettingsPacketData Data = new();

		public RocketSettingsRequestPacket()
		{
		}

		internal RocketSettingsRequestPacket(RocketSettingsPacketData data)
		{
			Data = data;
		}

		public void Serialize(BinaryWriter writer)
		{
			Data.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			Data = RocketSettingsPacketData.Deserialize(reader);
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (ShouldAccept(context))
				RocketSettingsSync.TryApplyRequestedSettings(Data);
		}

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
