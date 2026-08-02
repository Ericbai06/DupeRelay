using System.Collections.Generic;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class ClusterLocationFilterPacketData
	{
		internal const int MaxLocationCount = 256;

		public SyncTargetId TargetReference;
		public bool ActiveInSpace;
		public List<AxialI> ActiveLocations = new();

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid cluster location filter payload");

			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(ActiveInSpace);
			writer.Write(ActiveLocations.Count);
			foreach (AxialI location in ActiveLocations)
			{
				writer.Write(location.q);
				writer.Write(location.r);
			}
		}

		internal static ClusterLocationFilterPacketData Deserialize(BinaryReader reader)
		{
			var data = new ClusterLocationFilterPacketData
			{
				TargetReference = DlcLifecycleTargets.Deserialize(reader),
				ActiveInSpace = reader.ReadBoolean()
			};
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxLocationCount)
				throw new InvalidDataException($"Invalid cluster location count: {count}");

			var seen = new HashSet<AxialI>();
			for (int i = 0; i < count; i++)
			{
				int q = reader.ReadInt32();
				int r = reader.ReadInt32();
				if (!RocketSettingsPacketData.CoordinateWithinBounds(q, r))
					throw new InvalidDataException("Cluster location is out of bounds");
				AxialI location = AxialCoordinateSync.FromQr(q, r);
				if (!seen.Add(location))
					throw new InvalidDataException("Duplicate cluster location");
				data.ActiveLocations.Add(location);
			}
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid cluster location filter payload");
			return data;
		}

		internal bool IsWireValid()
		{
			if (!DlcLifecycleTargets.IsWireValid(TargetReference)
			    || TargetReference.Scope != CommandScope.Entity
			    || ActiveLocations == null || ActiveLocations.Count > MaxLocationCount)
				return false;
			var seen = new HashSet<AxialI>();
			foreach (AxialI location in ActiveLocations)
			{
				if (!RocketSettingsPacketData.CoordinateWithinBounds(location.q, location.r) ||
				    !seen.Add(location))
					return false;
			}
			return true;
		}
	}

	public sealed class ClusterLocationFilterRequestPacket : IPacket, IClientRelayable
	{
		public ClusterLocationFilterPacketData Data = new();
		public SyncTargetId ProposalTarget => Data.ProposalTarget;

		public ClusterLocationFilterRequestPacket()
		{
		}

		internal ClusterLocationFilterRequestPacket(ClusterLocationFilterPacketData data)
		{
			Data = data;
		}

		public void Serialize(BinaryWriter writer) => Data.Serialize(writer);

		public void Deserialize(BinaryReader reader) => Data = ClusterLocationFilterPacketData.Deserialize(reader);

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
