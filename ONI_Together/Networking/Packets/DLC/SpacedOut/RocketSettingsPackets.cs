using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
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
		public SyncTargetId TargetReference;
		public bool HasDestination;
		public int DestinationQ;
		public int DestinationR;
		public bool HasPad;
		public SyncTargetId PadReference;
		public bool Repeat;
		public bool RestrictWhenGrounded;

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid rocket settings payload");

			writer.Write((byte)TargetKind);
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(HasDestination);
			writer.Write(DestinationQ);
			writer.Write(DestinationR);
			writer.Write(HasPad);
			if (HasPad)
				DlcLifecycleTargets.Serialize(writer, PadReference);
			writer.Write(Repeat);
			writer.Write(RestrictWhenGrounded);
		}

		internal static RocketSettingsPacketData Deserialize(BinaryReader reader)
		{
			var data = new RocketSettingsPacketData
			{
				TargetKind = (RocketSettingsTarget)reader.ReadByte(),
				TargetReference = DlcLifecycleTargets.Deserialize(reader),
				HasDestination = reader.ReadBoolean(),
				DestinationQ = reader.ReadInt32(),
				DestinationR = reader.ReadInt32(),
				HasPad = reader.ReadBoolean(),
			};
			if (data.HasPad)
				data.PadReference = DlcLifecycleTargets.Deserialize(reader);
			data.Repeat = reader.ReadBoolean();
			data.RestrictWhenGrounded = reader.ReadBoolean();
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid rocket settings payload");
			return data;
		}

		internal bool IsWireValid()
		{
			if (!DlcLifecycleTargets.IsWireValid(TargetReference)
			    || TargetReference.Scope != CommandScope.Entity
			    || TargetKind > RocketSettingsTarget.ControlStation)
				return false;
			if (TargetKind == RocketSettingsTarget.ControlStation)
				return !HasDestination && DestinationQ == 0 && DestinationR == 0
				       && !HasPad && PadReference == null && !Repeat;
			if (RestrictWhenGrounded)
				return false;
			if (!HasDestination && HasPad)
				return false;
			if (HasDestination && !CoordinateWithinBounds(DestinationQ, DestinationR))
				return false;
			if (HasPad && (!DlcLifecycleTargets.IsWireValid(PadReference)
			               || PadReference.Scope != CommandScope.Building))
				return false;
			return HasPad || PadReference == null;
		}

		internal static bool CoordinateWithinBounds(int q, int r)
			=> q >= -MaxCoordinate && q <= MaxCoordinate &&
			   r >= -MaxCoordinate && r <= MaxCoordinate;

#if DEBUG
		internal string CanonicalEvidenceState()
			=> $"target={(byte)TargetKind},{TargetReference.WorldId},{TargetNetId}," +
				$"{TargetLifecycleRevision},{TargetReference.PrefabHash}|" +
				$"destination={HasDestination},{DestinationQ},{DestinationR}|" +
				$"pad={HasPad},{PadNetId}|repeat={Repeat}|restrict={RestrictWhenGrounded}";
#endif
	}

	public sealed class RocketSettingsRequestPacket :
		IPacket, IClientRelayable
	{
		public RocketSettingsPacketData Data = new();
		public SyncTargetId ProposalTarget => Data.ProposalTarget;
		public SyncTargetId PadReference => Data.PadReference;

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

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
